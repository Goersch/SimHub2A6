#include "WifiControl.h"
#include "WifiSecrets.h"
#include "BoardConfig.h"
#include <WiFi.h>
#include <DNSServer.h>
#include <Preferences.h>
#include <esp_random.h>
#include <mbedtls/gcm.h>
#include <mbedtls/platform_util.h>

namespace WifiControl {
namespace {
// One NVS blob atomically commits mode, SSID and authenticated ciphertext.
struct Stored {
  uint8_t version, client;
  char ssid[33];
  uint8_t nonce[12], tag[16], password[64];
};
Stored saved = {};
uint8_t key[32] = {};
SemaphoreHandle_t lock;
DNSServer dns;
bool storageReady = false, running = false, pending = false, scanning = false, scanPending = false;
bool connecting = false, connected = false, apActive = false, resetPending = false;
bool bootDown = false, bootArmed = false;
uint32_t bootAt = 0, connectAt = 0, connectedAt = 0, applyAt = 0;
const char* failure = "";
String scanResult = "[]", address;
constexpr uint32_t ConnectTimeoutMs = 20000, ApGraceMs = 10000;

struct Guard {
  Guard() { xSemaphoreTake(lock, portMAX_DELAY); }
  ~Guard() { xSemaphoreGive(lock); }
};
String quoted(const String& text) {
  String out = "\"";
  for (size_t i = 0; i < text.length(); ++i) {
    uint8_t c = uint8_t(text[i]);
    if (c == '"' || c == '\\') { out += '\\'; out += char(c); }
    else if (c < 32) { char escaped[7]; snprintf(escaped, sizeof(escaped), "\\u%04x", c); out += escaped; }
    else out += char(c);
  }
  return out + '"';
}
bool crypt(Stored& value, uint8_t* plain, bool encrypt) {
  mbedtls_gcm_context context;
  mbedtls_gcm_init(&context);
  int result = mbedtls_gcm_setkey(&context, MBEDTLS_CIPHER_ID_AES, key, 256);
  // Authenticate the version, mode and SSID together with the password.
  if (!result && encrypt) result = mbedtls_gcm_crypt_and_tag(&context, MBEDTLS_GCM_ENCRYPT,
    sizeof(value.password), value.nonce, sizeof(value.nonce),
    reinterpret_cast<const uint8_t*>(&value), offsetof(Stored, nonce), plain,
    value.password, sizeof(value.tag), value.tag);
  else if (!result) result = mbedtls_gcm_auth_decrypt(&context, sizeof(value.password),
    value.nonce, sizeof(value.nonce), reinterpret_cast<const uint8_t*>(&value),
    offsetof(Stored, nonce), value.tag, sizeof(value.tag), value.password, plain);
  mbedtls_gcm_free(&context);
  return result == 0;
}
bool save(bool client, const String& ssid, const String& password) {
  if (!storageReady) return false;
  Stored value = {};
  value.version = 1; value.client = client ? 1 : 0;
  ssid.toCharArray(value.ssid, sizeof(value.ssid));
  uint8_t plain[64] = {};
  memcpy(plain, password.c_str(), password.length());
  esp_fill_random(value.nonce, sizeof(value.nonce));
  bool ok = crypt(value, plain, true);
  mbedtls_platform_zeroize(plain, sizeof(plain));
  Preferences settings;
  if (ok) {
    ok = settings.begin("acc-wifi", false);
    if (ok) ok = settings.putBytes("settings", &value, sizeof(value)) == sizeof(value);
    settings.end();
  }
  if (ok) saved = value;
  return ok;
}
bool saveAccessPoint() {
  uint8_t plain[64] = {};
  bool readable = saved.version == 1 && crypt(saved, plain, false) && memchr(plain, 0, sizeof(plain));
  String password = readable ? String(reinterpret_cast<const char*>(plain)) : String("");
  bool ok = save(false, String(saved.ssid), password);
  if (password.length()) mbedtls_platform_zeroize(password.begin(), password.length());
  mbedtls_platform_zeroize(plain, sizeof(plain));
  return ok;
}
bool accessPoint() {
  WiFi.mode(WIFI_AP_STA); // STA is also needed for scanning available SSIDs.
  IPAddress ip(192,168,4,1);
  apActive = WiFi.softAPConfig(ip, ip, IPAddress(255,255,255,0), IPAddress(192,168,4,2), ip) &&
    WiFi.softAP("Accelerometer", WIFI_AP_PASSWORD, 1, false, 4);
  if (apActive) dns.start(53, "*", ip);
  return apActive;
}
void fallback(const char* reason) {
  WiFi.disconnect(false, true);
  connecting = connected = false;
  address = "";
  if (!apActive) accessPoint();
  failure = reason;
  // Persist the recovery mode so a failed network does not trap the next boot.
  if (!saveAccessPoint()) {
    failure = "wifi_save_error";
    // The radio still recovers even when flash storage is unavailable.
    saved.client = 0;
  }
}
void apply() {
  pending = false;
  failure = "";
  WiFi.disconnect(false, true);
  connecting = connected = false; address = "";
  if (!apActive && !accessPoint()) { failure = "wifi_ap_error"; return; }
  if (!saved.client) return;
  uint8_t plain[64] = {};
  if (!crypt(saved, plain, false) || !memchr(plain, 0, sizeof(plain))) {
    mbedtls_platform_zeroize(plain, sizeof(plain)); fallback("wifi_settings_error"); return;
  }
  WiFi.begin(saved.ssid, reinterpret_cast<const char*>(plain));
  mbedtls_platform_zeroize(plain, sizeof(plain));
  connecting = true; connectAt = millis();
}
}
void begin() {
  lock = xSemaphoreCreateMutex();
  pinMode(PIN_BOOT, INPUT_PULLUP);
  WiFi.persistent(false); // Never let the Wi-Fi driver persist plaintext credentials.
  WiFi.setAutoReconnect(false);
  Preferences settings;
  if (!settings.begin("acc-wifi", false)) { failure = "wifi_save_error"; return; }
  size_t keySize = settings.getBytesLength("key");
  if (!keySize) {
    esp_fill_random(key, sizeof(key));
    storageReady = settings.putBytes("key", key, sizeof(key)) == sizeof(key);
  } else storageReady = keySize == sizeof(key) && settings.getBytes("key", key, sizeof(key)) == sizeof(key);
  if (settings.getBytesLength("settings")) {
    uint8_t plain[64] = {};
    bool ok = storageReady && settings.getBytesLength("settings") == sizeof(saved) &&
      settings.getBytes("settings", &saved, sizeof(saved)) == sizeof(saved) &&
      saved.version == 1 && saved.client <= 1 && memchr(saved.ssid, 0, sizeof(saved.ssid)) &&
      crypt(saved, plain, false) && memchr(plain, 0, sizeof(plain)) && (!saved.client || saved.ssid[0]);
    mbedtls_platform_zeroize(plain, sizeof(plain));
    if (!ok) { saved = {}; failure = "wifi_settings_error"; }
  }
  settings.end();
  if (!storageReady) failure = "wifi_save_error";
}
bool start() {
  Guard guard;
  if (!accessPoint()) { failure = "wifi_ap_error"; return false; }
  running = true;
  // Preserve loading errors until a deliberate configuration change.
  const char* loadingError = failure;
  apply();
  if (*loadingError) failure = loadingError;
  return true;
}
void stop() {
  Guard guard;
  dns.stop(); WiFi.scanDelete(); WiFi.disconnect(false, true); WiFi.softAPdisconnect(true); WiFi.mode(WIFI_OFF);
  running = apActive = connecting = connected = scanning = scanPending = false;
  address = "";
}
void tick() {
  Guard guard;
  uint32_t now = millis();
  // Debounce and restart only after release: GPIO0 held during reset enters the ROM loader.
  if (digitalRead(PIN_BOOT) == LOW) {
    if (!bootDown) { bootAt = now; bootDown = true; }
    if (now - bootAt >= 50) bootArmed = true;
  } else if (bootDown) {
    bootDown = false;
    if (bootArmed) {
      if (saveAccessPoint()) resetPending = true;
      else failure = "wifi_save_error";
    }
    bootArmed = false;
  }
  if (!running || resetPending) return;
  if (pending && now - applyAt >= 500) {
    apply(); // Allow the POST response to reach the browser.
    // apply() sets connectAt after starting the radio. Do not compare that
    // timestamp with an older tick time: unsigned subtraction would wrap.
    now = millis();
  }
  if (scanPending && !connecting && !scanning && !pending) {
    scanPending = false;
    scanning = WiFi.scanNetworks(true) == WIFI_SCAN_RUNNING;
    if (!scanning) failure = "wifi_scan_error";
  }
  if (scanning) {
    int count = WiFi.scanComplete();
    if (count != WIFI_SCAN_RUNNING) {
      scanning = false; scanResult = "[";
      if (count < 0) failure = "wifi_scan_error";
      for (int i = 0; i < count && i < 40; ++i) {
        if (i) scanResult += ',';
        scanResult += quoted(WiFi.SSID(i));
      }
      scanResult += ']'; WiFi.scanDelete();
    }
  }
  if (connecting) {
    if (WiFi.status() == WL_CONNECTED) {
      connecting = false; connected = true; connectedAt = now;
      address = WiFi.localIP().toString();
    } else if (now - connectAt >= ConnectTimeoutMs) fallback("wifi_connect_error");
  } else if (connected) {
    if (WiFi.status() != WL_CONNECTED) fallback("wifi_connect_error");
    else if (apActive && now - connectedAt >= ApGraceMs) {
      dns.stop(); WiFi.softAPdisconnect(false); WiFi.mode(WIFI_STA); apActive = false;
    }
  }
  if (apActive) dns.processNextRequest();
}
bool resetRequested() { Guard guard; return resetPending; }
String status() {
  Guard guard;
  return String("{\"mode\":\"") + (saved.client ? "client" : "ap") + "\",\"ssid\":" + quoted(saved.ssid) +
    ",\"connecting\":" + (connecting || pending ? "true" : "false") +
    ",\"connected\":" + (connected ? "true" : "false") + ",\"ip\":" + quoted(address) +
    ",\"error\":" + quoted(failure) + "}";
}
String networks() {
  Guard guard;
  return String("{\"scanning\":") + (scanning || scanPending ? "true" : "false") + ",\"ssids\":" + scanResult + "}";
}
const char* scan() {
  Guard guard;
  if (pending || connecting || resetPending) return "busy";
  scanPending = true;
  return nullptr;
}
const char* configure(bool client, const String& ssid, const String& password) {
  Guard guard;
  if (pending || connecting || scanning || scanPending || resetPending) return "busy";
  if ((client && (!ssid.length() || ssid.length() > 32 ||
      (password.length() && (password.length() < 8 || password.length() > 63)))) ||
      ssid.indexOf('\n') >= 0 || ssid.indexOf('\r') >= 0) return "invalid_request";
  if (!(client ? save(true, ssid, password) : saveAccessPoint())) return "wifi_save_error";
  pending = true; applyAt = millis(); failure = "";
  return nullptr;
}
}
