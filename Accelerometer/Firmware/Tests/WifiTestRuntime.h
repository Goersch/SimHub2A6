#pragma once
// Host doubles exercise the production controller, not radio hardware or AES.
#include <algorithm>
#include <cassert>
#include <cstddef>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <map>
#include <string>
#include <vector>
class String : public std::string {
public:
  String() = default;
  using std::string::string;
  String(const std::string& value) : std::string(value) {}
  void toCharArray(char* out, size_t count) const { snprintf(out, count, "%s", c_str()); }
  int indexOf(char c) const { auto at = find(c); return at == npos ? -1 : int(at); }
  char* begin() { return empty() ? nullptr : &(*this)[0]; }
};
using SemaphoreHandle_t = int;
constexpr int portMAX_DELAY = 0, INPUT_PULLUP = 0, LOW = 0;
uint32_t testNow = 0;
int testButton = 1;
int xSemaphoreCreateMutex() { return 1; }
void xSemaphoreTake(int, int) {}
void xSemaphoreGive(int) {}
void pinMode(int, int) {}
int digitalRead(int) { return testButton; }
uint32_t millis() { return testNow; }
void esp_fill_random(void* out, size_t count) {
  static uint8_t seed = 0;
  auto bytes = static_cast<uint8_t*>(out);
  while (count--) *bytes++ = ++seed;
}
std::map<std::string, std::vector<uint8_t>> testNvs;
bool testWriteFails = false;
class Preferences {
public:
  bool begin(const char*, bool) { return true; }
  void end() {}
  size_t getBytesLength(const char* key) { return testNvs[key].size(); }
  size_t getBytes(const char* key, void* out, size_t count) {
    auto& bytes = testNvs[key];
    count = (std::min)(count, bytes.size()); memcpy(out, bytes.data(), count); return count;
  }
  size_t putBytes(const char* key, const void* value, size_t count) {
    if (testWriteFails) return 0;
    auto bytes = static_cast<const uint8_t*>(value);
    testNvs[key] = std::vector<uint8_t>(bytes, bytes + count); return count;
  }
};
class IPAddress {
public:
  IPAddress(int, int, int, int) {}
  String toString() { return "192.168.1.23"; }
};
constexpr int WIFI_AP_STA = 3, WIFI_STA = 1, WIFI_OFF = 0;
constexpr int WIFI_SCAN_RUNNING = -1, WL_CONNECTED = 3;
class TestWifi {
public:
  int state = 0, radioMode = 0, scanState = WIFI_SCAN_RUNNING, attempts = 0;
  uint32_t beginDelayMs = 0;
  bool ap = false, persistentStorage = true;
  String ssid, password;
  std::vector<String> available;
  void persistent(bool value) { persistentStorage = value; }
  void setAutoReconnect(bool) {}
  bool mode(int value) { radioMode = value; return true; }
  bool softAPConfig(IPAddress, IPAddress, IPAddress, IPAddress, IPAddress) { return true; }
  bool softAP(const char*, const char*, int, bool, int) { ap = true; return true; }
  void softAPdisconnect(bool) { ap = false; }
  void disconnect(bool, bool) { state = 0; }
  void begin(const char* name, const char* secret) {
    ssid = name; password = secret; ++attempts; testNow += beginDelayMs;
  }
  int status() { return state; }
  IPAddress localIP() { return IPAddress(192,168,1,23); }
  int scanNetworks(bool) { scanState = WIFI_SCAN_RUNNING; return scanState; }
  int scanComplete() { return scanState; }
  String SSID(int i) { return available[size_t(i)]; }
  void scanDelete() {}
} WiFi;
class DNSServer {
public:
  bool start(int, const char*, IPAddress) { return true; }
  void stop() {}
  void processNextRequest() {}
};
// Deliberate pass-through crypto double: tests below make no cryptographic claims.
struct mbedtls_gcm_context {};
constexpr int MBEDTLS_CIPHER_ID_AES = 1, MBEDTLS_GCM_ENCRYPT = 1;
bool testDecryptFails = false;
void mbedtls_gcm_init(mbedtls_gcm_context*) {}
void mbedtls_gcm_free(mbedtls_gcm_context*) {}
int mbedtls_gcm_setkey(mbedtls_gcm_context*, int, const uint8_t*, int) { return 0; }
int mbedtls_gcm_crypt_and_tag(mbedtls_gcm_context*, int, size_t n, const uint8_t*, size_t,
    const uint8_t*, size_t, const uint8_t* in, uint8_t* out, size_t tagSize, uint8_t* tag) {
  memcpy(out, in, n); memset(tag, 1, tagSize); return 0;
}
int mbedtls_gcm_auth_decrypt(mbedtls_gcm_context*, size_t n, const uint8_t*, size_t,
    const uint8_t*, size_t, const uint8_t*, size_t, const uint8_t* in, uint8_t* out) {
  if (testDecryptFails) return -1;
  memcpy(out, in, n); return 0;
}
void mbedtls_platform_zeroize(void* data, size_t n) { memset(data, 0, n); }
