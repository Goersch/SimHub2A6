#include "Autonomous.h"
#include "BoardConfig.h"
#include "SdConfig.generated.h"
#include "LoggerFormat.h"
#include "WebAssets.generated.h"
#if __has_include("WifiSecrets.h")
#include "WifiSecrets.h"
static_assert(sizeof(WIFI_AP_PASSWORD) >= 9 && sizeof(WIFI_AP_PASSWORD) <= 64,
              "Set a local Wi-Fi password of 8..63 bytes in WifiSecrets.h.");
#else
#error Missing local WifiSecrets.h: copy WifiSecrets.example.h and set your Wi-Fi password.
#endif
#include <WiFi.h>
#include <DNSServer.h>
#include <SPI.h>
#include <SD.h>
#include <esp_http_server.h>
#include <esp_timer.h>
#include <sys/time.h>
#include <time.h>
#include <ff.h>
#include <atomic>
#include <unistd.h>

namespace Autonomous {
namespace {
using LoggerFormat::Sample;
constexpr size_t HistorySize = 512, QueueSize = 2048, BlockSize = 8192;
SPIClass sdSpi(HSPI);
SemaphoreHandle_t disk;
QueueHandle_t queue;
portMUX_TYPE mux = portMUX_INITIALIZER_UNLOCKED;
Sample history[HistorySize];
uint32_t sequence = 0, bootId;
uint8_t sensorMask = 0;
uint64_t hostUntil = 0;
bool synchronized = false;
std::atomic<bool> accepting(false), startRequested(false), stopRequested(false), remountRequested(false);
std::atomic<uint32_t> lost(0), fifoFlagged(0);
// Below: file state is owned by the writer; disk also protects snapshots in HTTP.
FILE* recording = nullptr;
uint64_t recordingBytes = 0;
String currentPath, baseName;
const char* sdState = "sd_missing";
const char* recordState = "idle";
uint64_t totalBytes = 0, usedBytes = 0, origin = 0;
int64_t startUtc = 0;
unsigned part = 0;
uint32_t sessionNumber = 0;
char writeBlock[BlockSize];
size_t buffered = 0;
LoggerFormat::Assembler assembler;
DNSServer dns;
httpd_handle_t http = nullptr;
std::atomic<bool> serving(false);
std::atomic<unsigned> downloads(0);

bool hostPresent() {
  portENTER_CRITICAL(&mux); bool result = hostUntil > uint64_t(esp_timer_get_time()); portEXIT_CRITICAL(&mux);
  return result;
}
bool clockReady() {
  portENTER_CRITICAL(&mux); bool result = synchronized; portEXIT_CRITICAL(&mux); return result;
}
uint8_t mask() {
  portENTER_CRITICAL(&mux); uint8_t result = sensorMask; portEXIT_CRITICAL(&mux); return result;
}
int64_t utcNow() { timeval tv; gettimeofday(&tv, nullptr); return int64_t(tv.tv_sec) * 1000000 + tv.tv_usec; }
void space() {
  totalBytes = SD.totalBytes(); usedBytes = SD.usedBytes();
  if (totalBytes && usedBytes + 65536 >= totalBytes) sdState = "sd_full";
}
void mount() {
  SD.end(); totalBytes = usedBytes = 0;
  if (!SD.begin(SD_CS, sdSpi, SD_HZ, "/sd", 8, false) || SD.cardType() == CARD_NONE) { sdState = "sd_missing"; return; }
  // SD is the first/only FAT volume in this firmware. Reject FAT12/16/exFAT.
  FATFS* fs = nullptr; DWORD freeClusters;
  if (f_getfree("0:", &freeClusters, &fs) != FR_OK || !fs || fs->fs_type != FS_FAT32) {
    SD.end(); sdState = "sd_fat32"; return;
  }
  if (!SD.exists("/recordings") && !SD.mkdir("/recordings")) { sdState = "sd_error"; return; }
  sdState = "sd_ready"; space();
}
void fail() {
  accepting = false; space();
  bool full = totalBytes && usedBytes + 65536 >= totalBytes;
  recordState = full ? "record_full" : "record_error"; sdState = full ? "sd_full" : "sd_error";
}
bool writeBuffered() {
  if (!buffered) return true;
  size_t written = fwrite(writeBlock, 1, buffered, recording); recordingBytes += written;
  if (written != buffered) { fail(); return false; }
  buffered = 0; return true;
}
bool flushRecording() {
  if (fflush(recording) || fsync(fileno(recording))) { fail(); return false; }
  return true;
}
bool closeRecording() {
  bool closed = fclose(recording) == 0;
  if (!closed) fail();
  recording = nullptr;
  return closed;
}
bool openPart() {
  // Never append to an existing file, even after reset or a clock adjustment.
  do {
    currentPath = "/recordings/" + baseName + "_" + String(part++) + ".csv";
  } while (SD.exists(currentPath));
  recording = fopen(("/sd" + currentPath).c_str(), "wb"); recordingBytes = 0;
  if (!recording) { fail(); return false; }
  char header[1400];
  int n = snprintf(header, sizeof(header),
    "# magic=ACC4_RAW_CSV_V1\n# start_unix_us=%lld\n# clock_synchronized=%u\n"
    "# boot_id=%08lx\n# part=%u\n# sensors=4\n# axes=3\n# sensor_order=VL,VR,HL,HR\n"
    "# sample_rate_hz=%u\n# range_g=16\n# scale_g_per_lsb=0.0039\n# scale_m_s2_per_lsb=%.9f\n"
    "# unit=int16_lsb\n# relative_origin_esp_us=%llu\n"
    "# flags=bit1:fifo_overrun;bit2:timestamp_estimated\n"
    "# grouping=independent_sensor_fifos;see_per_sensor_timestamps\n"
    "relative_us,VL_X,VL_Y,VL_Z,VR_X,VR_Y,VR_Z,HL_X,HL_Y,HL_Z,HR_X,HR_Y,HR_Z,"
    "VL_us,VL_flags,VR_us,VR_flags,HL_us,HL_flags,HR_us,HR_flags,lost_samples,fifo_flagged_samples\n",
    (long long)startUtc, startUtc != 0, (unsigned long)bootId, part - 1, SAMPLE_RATE_HZ,
    double(ACCELERATION_SCALE), (unsigned long long)origin);
  if (n <= 0 || size_t(n) >= sizeof(header) || fwrite(header, 1, n, recording) != size_t(n)) { fail(); return false; }
  recordingBytes += n;
  return flushRecording();
}
void start() {
  if (recording || hostPresent()) return;
  if (strcmp(sdState, "sd_ready") || mask() != 15) { recordState = mask() != 15 ? "sensors_missing" : "record_error"; return; }
  xQueueReset(queue); buffered = 0;
  assembler.clear(); lost = 0; fifoFlagged = 0;
  origin = esp_timer_get_time(); startUtc = clockReady() ? utcNow() : 0;
  char name[96];
  if (startUtc) {
    time_t seconds = startUtc / 1000000; tm utc; gmtime_r(&seconds, &utc);
    strftime(name, sizeof(name), "%Y-%m-%d_%H-%M-%S", &utc);
  } else snprintf(name, sizeof(name), "unsynced_%08lx_%llu", (unsigned long)bootId, (unsigned long long)origin);
  baseName = String(name) + "_s" + String(++sessionNumber); part = 0;
  if (openPart()) { recordState = "recording"; accepting = true; }
}
void consume(const Sample& s) {
  if (s.us < origin) return;
  Sample row[4]; uint32_t discarded = 0;
  bool complete = assembler.push(s, row, discarded); lost += discarded;
  if (!complete) return;
  char line[384]; size_t n = LoggerFormat::row(line, sizeof(line), row, origin, lost, fifoFlagged);
  if (!n) { lost += 4; return; }
  if (LoggerFormat::needsSplit(recordingBytes, buffered, n)) {
    if (!writeBuffered()) return;
    bool flushed = flushRecording(), closed = closeRecording();
    if (!flushed || !closed) return;
    if (!openPart()) return;
  }
  if (buffered + n > BlockSize && !writeBuffered()) return;
  memcpy(writeBlock + buffered, line, n); buffered += n;
}
void finish() {
  accepting = false;
  // Producer never waits for this drain. Samples arriving after stop are live-only.
  Sample s;
  while (recording && !strcmp(recordState, "recording") && xQueueReceive(queue, &s, 0) == pdTRUE) consume(s);
  lost += uxQueueMessagesWaiting(queue); xQueueReset(queue);
  lost += assembler.clear();
  if (recording) {
    writeBuffered();
    char footer[160];
    int n = snprintf(footer, sizeof(footer), "# end_lost_samples=%lu\n# end_fifo_flagged_samples=%lu\n", (unsigned long)lost.load(), (unsigned long)fifoFlagged.load());
    if (fwrite(footer, 1, n, recording) != size_t(n)) fail();
    flushRecording(); closeRecording();
  }
  buffered = 0; currentPath = "";
  if (!strcmp(recordState, "recording")) recordState = "idle";
  space();
}
void writer(void*) {
  xSemaphoreTake(disk, portMAX_DELAY); mount(); xSemaphoreGive(disk);
  uint64_t lastFlush = esp_timer_get_time(), lastProbe = lastFlush;
  for (;;) {
    xSemaphoreTake(disk, portMAX_DELAY);
    if (stopRequested.exchange(false) || (currentPath.length() && (hostPresent() || mask() != 15 || !accepting))) finish();
    if (remountRequested.exchange(false) && !recording && !downloads) mount();
    if (startRequested.exchange(false)) start();
    Sample s;
    for (int i = 0; i < 128 && recording && accepting && xQueueReceive(queue, &s, 0) == pdTRUE; ++i) consume(s);
    uint64_t now = esp_timer_get_time();
    if (totalBytes && now - lastProbe >= 5000000) {
      uint8_t sector[512];
      if (!SD.readRAW(sector, 0)) { sdState = "sd_error"; accepting = false; recordState = "record_error"; }
      lastProbe = now;
    }
    if (recording && now - lastFlush >= 1000000) {
      if (writeBuffered()) flushRecording();
      space();
      if (!strcmp(sdState, "sd_full")) { accepting = false; recordState = "record_full"; }
      lastFlush = now;
    }
    xSemaphoreGive(disk); vTaskDelay(pdMS_TO_TICKS(2));
  }
}
esp_err_t json(httpd_req_t* r, const String& value) {
  httpd_resp_set_type(r, "application/json"); httpd_resp_set_hdr(r, "Cache-Control", "no-store");
  return httpd_resp_send(r, value.c_str(), value.length());
}
esp_err_t error(httpd_req_t* r, const char* status, const char* key) {
  httpd_resp_set_status(r, status); return json(r, String("{\"error\":\"") + key + "\"}");
}
String query(httpd_req_t* r, const char* key) {
  char all[256], value[128];
  if (httpd_req_get_url_query_str(r, all, sizeof(all)) != ESP_OK || httpd_query_key_value(all, key, value, sizeof(value)) != ESP_OK) return "";
  return String(value);
}
bool diskLock(httpd_req_t* r) {
  if (xSemaphoreTake(disk, pdMS_TO_TICKS(100)) == pdTRUE) return true;
  error(r, "503 Service Unavailable", "busy"); return false;
}
esp_err_t statusHandler(httpd_req_t* r) {
  if (!diskLock(r)) return ESP_OK;
  String out = "{\"sd\":\"" + String(sdState) + "\",\"state\":\"" + recordState + "\",\"recording\":" + (accepting ? "true" : "false") +
    ",\"path\":\"" + currentPath + "\",\"total\":" + String((unsigned long long)totalBytes) + ",\"used\":" + String((unsigned long long)usedBytes) +
    ",\"lost\":" + String(lost.load()) + ",\"fifo\":" + String(fifoFlagged.load()) + ",\"sensors\":" + String(mask()) +
    ",\"synced\":" + (clockReady() ? "true" : "false") + ",\"unix_ms\":" + String((long long)(utcNow() / 1000)) + "}";
  xSemaphoreGive(disk); return json(r, out);
}
esp_err_t liveHandler(httpd_req_t* r) {
  uint32_t after = strtoul(query(r, "after").c_str(), nullptr, 10), end;
  portENTER_CRITICAL(&mux); end = sequence; portEXIT_CRITICAL(&mux);
  uint32_t distance = end - after;
  bool gap = distance > HistorySize;
  if (gap) after = end - HistorySize;
  httpd_resp_set_type(r, "application/json"); httpd_resp_set_hdr(r, "Cache-Control", "no-store");
  String intro = "{\"next\":" + String(end) + ",\"gap\":" + (gap ? "true" : "false") + ",\"samples\":[";
  if (httpd_resp_send_chunk(r, intro.c_str(), intro.length()) != ESP_OK) return ESP_FAIL;
  char batch[2048]; size_t used = 0; bool first = true;
  for (uint32_t pos = after; pos != end; ++pos) {
    Sample s;
    portENTER_CRITICAL(&mux); s = history[pos % HistorySize]; portEXIT_CRITICAL(&mux);
    if (s.sequence != pos) continue; // Writer wrapped while a slow client was sending.
    int n = snprintf(batch + used, sizeof(batch) - used, "%s[%lu,%u,%llu,%d,%d,%d,%u]", first ? "" : ",", (unsigned long)s.sequence, s.sensor, (unsigned long long)s.us, s.raw[0], s.raw[1], s.raw[2], s.flags);
    used += n; first = false;
    if (used > sizeof(batch) - 128) {
      if (httpd_resp_send_chunk(r, batch, used) != ESP_OK) return ESP_FAIL;
      used = 0;
    }
  }
  if (used && httpd_resp_send_chunk(r, batch, used) != ESP_OK) return ESP_FAIL;
  httpd_resp_send_chunk(r, "]}", 2); return httpd_resp_send_chunk(r, nullptr, 0);
}
esp_err_t filesHandler(httpd_req_t* r) {
  if (!diskLock(r)) return ESP_OK;
  if (!totalBytes) { xSemaphoreGive(disk); return error(r, "503 Service Unavailable", "sd_missing"); }
  unsigned offset = strtoul(query(r, "offset").c_str(), nullptr, 10), index = 0, count = 0;
  File dir = SD.open("/recordings");
  String out = "{\"files\":[";
  File file;
  while ((file = dir.openNextFile())) {
    const char* name = file.name();
    if (!file.isDirectory() && LoggerFormat::validName(name)) {
      if (index++ >= offset) {
        if (count) out += ',';
        out += "{\"name\":\"" + String(name) + "\",\"size\":" + String(file.size()) + ",\"unix_s\":" + String((long long)file.getLastWrite()) +
          ",\"active\":" + (currentPath == String("/recordings/") + name ? "true" : "false") + "}";
        ++count;
      }
    }
    file.close(); if (count == 32) break;
  }
  dir.close(); out += "],\"next\":" + String(count == 32 ? offset + count : 0) + "}";
  xSemaphoreGive(disk); return json(r, out);
}
struct Download { httpd_req_t* request; File file; };
void transfer(void* arg) {
  Download* d = static_cast<Download*>(arg);
  httpd_resp_set_type(d->request, "text/csv");
  httpd_resp_set_hdr(d->request, "Content-Disposition", "attachment");
  char buffer[4096];
  while (serving && !hostPresent()) {
    xSemaphoreTake(disk, portMAX_DELAY);
    int n = d->file.read(reinterpret_cast<uint8_t*>(buffer), sizeof(buffer));
    xSemaphoreGive(disk);
    if (n <= 0 || httpd_resp_send_chunk(d->request, buffer, n) != ESP_OK) break;
    vTaskDelay(1);
  }
  httpd_resp_send_chunk(d->request, nullptr, 0);
  xSemaphoreTake(disk, portMAX_DELAY); d->file.close(); xSemaphoreGive(disk);
  httpd_req_async_handler_complete(d->request); delete d; --downloads; vTaskDelete(nullptr);
}
esp_err_t downloadHandler(httpd_req_t* r) {
  String name = query(r, "name");
  if (!LoggerFormat::validName(name.c_str())) return error(r, "400 Bad Request", "invalid_file");
  if (downloads >= 2) return error(r, "503 Service Unavailable", "busy");
  if (!diskLock(r)) return ESP_OK;
  String path = "/recordings/" + name;
  if (path == currentPath) { xSemaphoreGive(disk); return error(r, "409 Conflict", "active_file"); }
  File file = SD.open(path, FILE_READ);
  if (file) ++downloads; // Reserve under disk lock, also excluding remounts.
  xSemaphoreGive(disk);
  if (!file) return error(r, "404 Not Found", "invalid_file");
  auto* d = new (std::nothrow) Download;
  if (!d) { xSemaphoreTake(disk, portMAX_DELAY); file.close(); --downloads; xSemaphoreGive(disk); return error(r, "503 Service Unavailable", "busy"); }
  d->file = file;
  if (httpd_req_async_handler_begin(r, &d->request) != ESP_OK) {
    xSemaphoreTake(disk, portMAX_DELAY); d->file.close(); --downloads; xSemaphoreGive(disk); delete d; return ESP_FAIL;
  }
  if (xTaskCreatePinnedToCore(transfer, "SD-download", 8192, d, 1, nullptr, 0) != pdPASS) {
    error(d->request, "503 Service Unavailable", "busy"); httpd_req_async_handler_complete(d->request);
    xSemaphoreTake(disk, portMAX_DELAY); d->file.close(); xSemaphoreGive(disk); delete d; --downloads;
  }
  return ESP_OK;
}
esp_err_t commandHandler(httpd_req_t* r) {
  // A custom same-origin header prevents cross-origin form submissions from
  // silently deleting files or changing recordings. No CORS is enabled.
  char intent[16];
  if (httpd_req_get_hdr_value_str(r, "X-Accelerometer", intent, sizeof(intent)) != ESP_OK || strcmp(intent, "1")) return error(r, "403 Forbidden", "invalid_request");
  if (hostPresent()) return error(r, "409 Conflict", "usb_active");
  String command = query(r, "do");
  if (command == "time") {
    String value = query(r, "ms");
    if (value.length() < 12 || value.length() > 15) return error(r, "400 Bad Request", "invalid_time");
    for (size_t i = 0; i < value.length(); ++i) if (!isDigit(value[i])) return error(r, "400 Bad Request", "invalid_time");
    int64_t ms = strtoll(value.c_str(), nullptr, 10);
    if (ms < 946684800000LL || ms > 253402300799999LL) return error(r, "400 Bad Request", "invalid_time");
    if (query(r, "if_unsynced") != "1" || !clockReady()) setUtc(ms * 1000);
  } else if (command == "start") {
    if (!diskLock(r)) return ESP_OK;
    bool ready = !strcmp(sdState, "sd_ready") && mask() == 15;
    xSemaphoreGive(disk);
    if (!ready) return error(r, "409 Conflict", mask() == 15 ? "record_error" : "sensors_missing");
    startRequested = true;
  } else if (command == "stop") { startRequested = false; accepting = false; stopRequested = true; }
  else if (command == "mount") remountRequested = true;
  else if (command == "delete") {
    String name = query(r, "name");
    if (!LoggerFormat::validName(name.c_str())) return error(r, "400 Bad Request", "invalid_file");
    if (!diskLock(r)) return ESP_OK;
    String path = "/recordings/" + name;
    if (path == currentPath || downloads) { xSemaphoreGive(disk); return error(r, "409 Conflict", "active_file"); }
    bool removed = SD.remove(path);
    if (removed) { if (!strcmp(sdState, "sd_full")) sdState = "sd_ready"; space(); }
    xSemaphoreGive(disk);
    if (!removed) return error(r, "500 Internal Server Error", "delete_error");
  } else return error(r, "400 Bad Request", "invalid_request");
  return json(r, "{\"ok\":true}");
}
esp_err_t pageHandler(httpd_req_t* r) {
  httpd_resp_set_type(r, "text/html; charset=utf-8");
  httpd_resp_set_hdr(r, "Cache-Control", "no-store");
  return httpd_resp_send(r, WEB_PAGE, sizeof(WEB_PAGE) - 1);
}
esp_err_t portalHandler(httpd_req_t* r) {
  httpd_resp_set_status(r, "302 Found"); httpd_resp_set_hdr(r, "Location", "http://192.168.4.1/");
  return httpd_resp_send(r, nullptr, 0);
}
void route(const char* path, httpd_method_t method, esp_err_t (*fn)(httpd_req_t*)) {
  httpd_uri_t uri = {}; uri.uri = path; uri.method = method; uri.handler = fn; httpd_register_uri_handler(http, &uri);
}
bool startNetwork() {
  WiFi.mode(WIFI_AP);
  IPAddress ip(192,168,4,1);
  // Core 3.3.12 offers DNS through DHCP only when the explicit DNS argument
  // is nonzero. A wildcard listener alone is insufficient for captive probes.
  if (!WiFi.softAPConfig(ip, ip, IPAddress(255,255,255,0), IPAddress(192,168,4,2), ip) ||
      !WiFi.softAP("Accelerometer", WIFI_AP_PASSWORD, 1, false, 4)) return false;
  if (!dns.start(53, "*", ip)) return false;
  httpd_config_t config = HTTPD_DEFAULT_CONFIG();
  config.core_id = 0; config.stack_size = 8192; config.max_open_sockets = 7; config.max_uri_handlers = 8;
  config.lru_purge_enable = true; config.send_wait_timeout = 2; config.recv_wait_timeout = 2;
  config.uri_match_fn = httpd_uri_match_wildcard;
  if (httpd_start(&http, &config) != ESP_OK) { http = nullptr; return false; }
  route("/", HTTP_GET, pageHandler); route("/status", HTTP_GET, pageHandler); route("/api/status", HTTP_GET, statusHandler);
  route("/api/live", HTTP_GET, liveHandler); route("/api/files", HTTP_GET, filesHandler);
  route("/api/download", HTTP_GET, downloadHandler); route("/api/command", HTTP_POST, commandHandler);
  // Includes Apple's hotspot-detect, Android generate_204, Windows connecttest/
  // ncsi and arbitrary DNS hostnames. Always redirect to the AP's literal IP.
  route("/*", HTTP_GET, portalHandler); return true;
}
void network(void*) {
  for (;;) {
    if (hostPresent()) {
      if (serving.exchange(false)) {
        dns.stop();
        // Asynchronous transfers exit within the bounded socket-send timeout.
        while (downloads) vTaskDelay(pdMS_TO_TICKS(10));
        if (http) { httpd_stop(http); http = nullptr; }
        WiFi.softAPdisconnect(true); WiFi.mode(WIFI_OFF);
      }
    } else if (!serving) {
      serving = startNetwork();
      if (!serving) { dns.stop(); WiFi.mode(WIFI_OFF); vTaskDelay(pdMS_TO_TICKS(1000)); }
    }
    if (serving) dns.processNextRequest();
    vTaskDelay(pdMS_TO_TICKS(2));
  }
}
}
void begin(uint32_t boot) {
  bootId = boot; disk = xSemaphoreCreateMutex(); queue = xQueueCreate(QueueSize, sizeof(Sample));
  if (!disk || !queue) return; // Sensor/USB acquisition remains available.
  sdSpi.begin(SD_SCK, SD_MISO, SD_MOSI, SD_CS);
  if (xTaskCreatePinnedToCore(writer, "SD-writer", 8192, nullptr, 1, nullptr, 0) != pdPASS) return;
  xTaskCreatePinnedToCore(network, "AP-DNS", 4096, nullptr, 1, nullptr, 0);
}
void sensors(uint8_t value) { portENTER_CRITICAL(&mux); sensorMask = value; portEXIT_CRITICAL(&mux); }
void sample(uint8_t sensor, uint64_t us, const int16_t raw[3], uint8_t flags) {
  Sample s = {}; s.sensor = sensor; s.us = us; s.flags = flags; memcpy(s.raw, raw, sizeof(s.raw));
  portENTER_CRITICAL(&mux); s.sequence = sequence; history[sequence++ % HistorySize] = s; portEXIT_CRITICAL(&mux);
  if (accepting) {
    if (flags & 2) ++fifoFlagged;
    if (xQueueSend(queue, &s, 0) != pdTRUE) ++lost;
  }
}
void hostActivity(uint32_t leaseSeconds) {
  portENTER_CRITICAL(&mux);
  uint64_t until = esp_timer_get_time() + uint64_t(leaseSeconds) * 1000000;
  if (until > hostUntil) hostUntil = until;
  portEXIT_CRITICAL(&mux);
  startRequested = false; accepting = false; stopRequested = true;
}
void hostDisconnected() { portENTER_CRITICAL(&mux); hostUntil = 0; portEXIT_CRITICAL(&mux); }
void setUtc(int64_t utcUs) {
  timeval tv = {}; tv.tv_sec = utcUs / 1000000; tv.tv_usec = utcUs % 1000000;
  if (settimeofday(&tv, nullptr) == 0) { portENTER_CRITICAL(&mux); synchronized = true; portEXIT_CRITICAL(&mux); }
}
}
