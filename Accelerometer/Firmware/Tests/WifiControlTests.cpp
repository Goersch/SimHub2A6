#include "WifiTestRuntime.h"
#include "WifiControl.cpp"

bool contains(const String& text, const char* value) { return text.find(value) != String::npos; }
void advance(uint32_t ms) { testNow += ms; WifiControl::tick(); }
int main() {
  using namespace WifiControl;
  begin(); assert(start());
  assert(!WiFi.persistentStorage && WiFi.ap);
  assert(contains(status(), "\"mode\":\"ap\""));
  assert(!scan()); tick();
  assert(configure(true, "House & Garden", "test-secret"));
  assert(contains(networks(), "\"scanning\":true"));
  WiFi.available = {"House & Garden", "SSID\"<unsafe>"}; WiFi.scanState = 2; tick();
  assert(contains(networks(), "SSID\\\"<unsafe>"));
  assert(!configure(true, "House & Garden", "test-secret"));
  assert(WiFi.attempts == 0); advance(499); assert(WiFi.attempts == 0);
  WiFi.beginDelayMs = 1; // Real radio calls can advance millis() within tick().
  advance(1); assert(WiFi.attempts == 1 && WiFi.password == "test-secret");
  WiFi.beginDelayMs = 0;
  assert(contains(status(), "\"connecting\":true"));
  assert(!contains(status(), "wifi_connect_error"));
  advance(19999);
  assert(contains(status(), "\"connecting\":true"));
  assert(!contains(status(), "test-secret"));
  assert(configure(true, "other", "test-secret")); // Busy during connect.
  WiFi.state = WL_CONNECTED; tick();
  assert(contains(status(), "192.168.1.23") && WiFi.ap);
  advance(9999); assert(WiFi.ap); advance(1); assert(!WiFi.ap && WiFi.radioMode == WIFI_STA);

  // Simulate process restart: reload the actual committed blob and decrypt it.
  stop(); saved = {}; begin(); assert(start());
  assert(WiFi.ssid == "House & Garden" && WiFi.password == "test-secret");
  advance(20000);
  assert(WiFi.ap && contains(status(), "wifi_connect_error"));
  assert(contains(status(), "\"mode\":\"ap\""));
  assert(!configure(true, "House & Garden", "test-secret")); advance(500);
  WiFi.state = WL_CONNECTED; tick(); advance(10000);
  WiFi.state = 0; tick(); // Loss after successful connection recovers too.
  assert(WiFi.ap && contains(status(), "wifi_connect_error"));

  auto previous = testNvs["settings"];
  testWriteFails = true;
  assert(configure(true, "other", "test-secret"));
  assert(testNvs["settings"] == previous);
  testWriteFails = false;
  assert(configure(true, "", "test-secret"));
  assert(configure(true, "test", "short"));
  assert(configure(true, String(33, 'a'), "test-secret"));
  assert(configure(true, "test", String(64, 'a')));
  assert(!configure(true, "Open network", "")); advance(500);
  WiFi.state = WL_CONNECTED; tick();
  assert(WiFi.password.empty());

  // BOOT is debounced, works with the radio disabled, and waits for release.
  stop();
  testButton = LOW; tick(); advance(20); testButton = 1; tick(); assert(!resetRequested());
  testWriteFails = true;
  testButton = LOW; tick(); advance(50); testButton = 1; tick();
  assert(!resetRequested() && contains(status(), "wifi_save_error"));
  testWriteFails = false;
  testButton = LOW; tick(); advance(50); assert(!resetRequested());
  testButton = 1; tick(); assert(resetRequested());
  assert(contains(status(), "\"mode\":\"ap\""));
  resetPending = false; saved = {}; begin(); assert(start());
  assert(contains(status(), "\"mode\":\"ap\""));
  assert(!connecting); // BOOT recovery persists across reboot.
  testDecryptFails = true; stop(); begin(); assert(start());
  assert(contains(status(), "wifi_settings_error") && WiFi.ap);
  puts("Wi-Fi controller tests passed (host doubles; no hardware/AES validation).");
}
