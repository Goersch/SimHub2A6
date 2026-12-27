#include "Autonomous.h"
#include "BoardConfig.h"
#include "LoggerFormat.h"
#include "WebLive.h"
#include "SystemUsage.h"
#include "SdMount.h"
#include "ArchiveFormat.h"
#include "FileListing.h"
#include "DailyArchive.h"
#include "WebAssets.generated.h"
#if __has_include("WifiSecrets.h")
#include "WifiSecrets.h"
static_assert(sizeof(WIFI_AP_PASSWORD) >= 9 && sizeof(WIFI_AP_PASSWORD) <= 64,
              "Set a local Wi-Fi password of 8..63 bytes in WifiSecrets.h.");
#else
#error Missing local WifiSecrets.h: copy WifiSecrets.example.h and set your Wi-Fi password.
#endif
#include <WiFi.h>
#include "WifiControl.h"
#include <SPI.h>
#include <SD.h>
#include <esp_http_server.h>
#include <esp_timer.h>
#include <esp_heap_caps.h>
#include <freertos/idf_additions.h>
#include <sys/time.h>
#include <time.h>
#include <ff.h>
#include <atomic>
#include <memory>
#include <unistd.h>
#include <stdarg.h>
#include <utime.h>
#include <dirent.h>
#include <mbedtls/platform_util.h>

namespace Autonomous {
namespace {
using LoggerFormat::Sample;
constexpr size_t QueueSize = 2048, BlockSize = 8192;
SPIClass sdSpi(HSPI);
SemaphoreHandle_t disk;
QueueHandle_t queue;
QueueHandle_t runtimeLogQueue;
portMUX_TYPE mux = portMUX_INITIALIZER_UNLOCKED;
WebLive::Entry fallbackHistory[WebLive::FallbackCapacity];
WebLive::History liveHistory(fallbackHistory, WebLive::FallbackCapacity);
uint32_t bootId;
portMUX_TYPE sdReportMux = portMUX_INITIALIZER_UNLOCKED;
SdMount::Report sdReport;
uint8_t sensorMask = 0;
uint64_t hostUntil = 0;
bool synchronized = false;
std::atomic<bool> accepting(false), startRequested(false), stopRequested(false), remountRequested(false);
std::atomic<bool> sensorDetectionRequested(false), sensorDetectionActive(false);
std::atomic<bool> mounting(true);
std::atomic<uint32_t> lost(0), fifoFlagged(0);
std::atomic<uint16_t> activeFilterCutoffHz(1);
std::atomic<uint16_t> activeRecordIntervalSamples(3);
// Below: file state is owned by the writer; disk also protects snapshots in HTTP.
FILE* recording = nullptr;
FILE* runtimeLog = nullptr;
String runtimeLogPath;
int64_t runtimeLogDay = -1;
int64_t lastLogCleanupDay = -1;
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
struct RuntimeLogEntry {
  char line[192];
};
struct WebSettings {
  unsigned windowSeconds;
  bool autoYAxis;
  uint32_t yLimitMilli;
  bool showAngles;
  uint8_t axesMask;
  uint16_t filterCutoffHz;
  uint16_t recordIntervalSamples;
};
constexpr WebSettings DefaultWebSettings = {10, true, 20000, false, 7, 1, 3};
WebSettings webSettings = DefaultWebSettings;
LoggerFormat::SampleDecimator recordingDecimator;
bool flushRuntimeLog() {
  if (!runtimeLog) return false;
  if (!fflush(runtimeLog) && !fsync(fileno(runtimeLog))) return true;
  fclose(runtimeLog);
  runtimeLog = nullptr;
  runtimeLogPath = "";
  return false;
}
void runtimeLogRecord(const char* format, ...) {
  if (!runtimeLogQueue) return;
  RuntimeLogEntry entry = {};
  va_list args;
  va_start(args, format);
  int n = vsnprintf(entry.line, sizeof(entry.line), format, args);
  va_end(args);
  if (n <= 0) return;
  xQueueSend(runtimeLogQueue, &entry, 0);
}
bool createRuntimeLog(FILE*& result, String& path, int64_t& openedDay) {
  if (strcmp(sdState, "sd_ready")) return false;
  if (!SD.exists("/logs") && !SD.mkdir("/logs")) return false;
  char name[96];
  unsigned unique = 0;
  do {
    if (unique)
      snprintf(name, sizeof(name), "boot_%08lx_%llu_%u.log", (unsigned long)bootId, (unsigned long long)esp_timer_get_time(), unique);
    else
      snprintf(name, sizeof(name), "boot_%08lx_%llu.log", (unsigned long)bootId, (unsigned long long)esp_timer_get_time());
    ++unique;
  } while (SD.exists(String("/logs/") + name));
  String newPath = "/logs/" + String(name);
  FILE* file = fopen(("/sd" + newPath).c_str(), "wb");
  if (!file) return false;
  int64_t unixUs = utcNow();
  int64_t newDay = clockReady() ? DailyArchive::day(unixUs / 1000000) : -1;
  char header[256];
  int n = snprintf(header, sizeof(header),
    "# boot_id=%08lx\n# boot_monotonic_us=%llu\n# start_unix_us=%lld\n"
    "# free_heap_bytes=%u\n",
    (unsigned long)bootId, (unsigned long long)esp_timer_get_time(),
    (long long)unixUs, (unsigned)ESP.getFreeHeap());
  if (n <= 0 || size_t(n) >= sizeof(header) || fwrite(header, 1, n, file) != size_t(n) || !DailyArchive::durable(file)) {
    fclose(file); SD.remove(newPath); return false;
  }
  result = file; path = newPath; openedDay = newDay;
  return true;
}
bool openRuntimeLog() {
  if (runtimeLog) return true;
  return createRuntimeLog(runtimeLog, runtimeLogPath, runtimeLogDay);
}
void writeRuntimeLogQueue() {
  if (!runtimeLog) return;
  RuntimeLogEntry entry;
  while (xQueueReceive(runtimeLogQueue, &entry, 0) == pdTRUE) {
    size_t length = strlen(entry.line);
    if (fwrite(entry.line, 1, length, runtimeLog) != length) {
      flushRuntimeLog();
      return;
    }
  }
}
void rotateRuntimeLog() {
  if (!runtimeLog) { openRuntimeLog(); return; }
  if (!clockReady()) return;
  int64_t now = utcNow() / 1000000;
  if (runtimeLogDay < 0) { runtimeLogDay = DailyArchive::day(now); return; }
  if (!DailyArchive::logRotationDue(runtimeLogDay, now)) return;
  FILE* replacement = nullptr; String path; int64_t openedDay = -1;
  // Keep the existing log writable until the replacement header is durable.
  // Card-full/write errors are retried at the next check without losing it.
  if (!createRuntimeLog(replacement, path, openedDay)) return;
  writeRuntimeLogQueue();
  bool flushed = flushRuntimeLog();
  if (runtimeLog) fclose(runtimeLog);
  runtimeLog = replacement; runtimeLogPath = path; runtimeLogDay = openedDay;
  runtimeLogRecord("event=log_rotate previous_flush_success=%u\n", flushed ? 1U : 0U);
}
bool readSettingNumber(const char* line, const char* key, long& result) {
  size_t keyLength = strlen(key);
  if (strncmp(line, key, keyLength) || line[keyLength] != '=') return false;
  const char* value = line + keyLength + 1;
  char* end = nullptr;
  long parsed = strtol(value, &end, 10);
  if (end == value) return false;
  while (*end == ' ' || *end == '\r' || *end == '\n') ++end;
  if (*end) return false;
  result = parsed;
  return true;
}
bool readWebSettingsFile(const char* path, WebSettings& settings) {
  FILE* file = fopen(path, "rb");
  if (!file) return false;
  char line[96];
  bool inWebSection = false;
  while (fgets(line, sizeof(line), file)) {
    if (!strcmp(line, "[Web]\n") || !strcmp(line, "[Web]\r\n")) { inWebSection = true; continue; }
    if (!inWebSection) continue;
    long value;
    if (readSettingNumber(line, "window_seconds", value) &&
        (value == 1 || value == 5 || value == 10 || value == 30 || value == 60))
      settings.windowSeconds = unsigned(value);
    else if (readSettingNumber(line, "auto_y_axis", value) && (value == 0 || value == 1))
      settings.autoYAxis = value != 0;
    else if (readSettingNumber(line, "y_limit_milli", value) && value >= 10 && value <= 100000000)
      settings.yLimitMilli = uint32_t(value);
    else if (readSettingNumber(line, "chart_mode", value) && (value == 0 || value == 1))
      settings.showAngles = value != 0;
    else if (readSettingNumber(line, "axis_x", value) && (value == 0 || value == 1))
      settings.axesMask = uint8_t((settings.axesMask & ~1) | (value ? 1 : 0));
    else if (readSettingNumber(line, "axis_y", value) && (value == 0 || value == 1))
      settings.axesMask = uint8_t((settings.axesMask & ~2) | (value ? 2 : 0));
    else if (readSettingNumber(line, "axis_z", value) && (value == 0 || value == 1))
      settings.axesMask = uint8_t((settings.axesMask & ~4) | (value ? 4 : 0));
    else if (readSettingNumber(line, "gravity_filter_hz", value) && value >= 1 && value <= 399)
      settings.filterCutoffHz = uint16_t(value);
    else if (readSettingNumber(line, "record_interval_samples", value) && value >= 1 && value <= 1000)
      settings.recordIntervalSamples = uint16_t(value);
  }
  bool ok = !ferror(file);
  fclose(file);
  return ok && inWebSection;
}
bool writeWebSettingsFile(const WebSettings& settings) {
  FILE* file = fopen("/sd/settings.ini.tmp", "wb");
  if (!file) return false;
  bool ok = fprintf(file,
    "[Web]\nwindow_seconds=%u\nauto_y_axis=%u\ny_limit_milli=%lu\nchart_mode=%u\n"
    "axis_x=%u\naxis_y=%u\naxis_z=%u\ngravity_filter_hz=%u\nrecord_interval_samples=%u\n",
    settings.windowSeconds, settings.autoYAxis ? 1U : 0U,
    (unsigned long)settings.yLimitMilli, settings.showAngles ? 1U : 0U,
    settings.axesMask & 1 ? 1U : 0U, settings.axesMask & 2 ? 1U : 0U,
    settings.axesMask & 4 ? 1U : 0U, unsigned(settings.filterCutoffHz),
    unsigned(settings.recordIntervalSamples)) > 0;
  if (fflush(file) || fsync(fileno(file))) ok = false;
  if (fclose(file)) ok = false;
  if (!ok) { SD.remove("/settings.ini.tmp"); return false; }
  bool hadSettings = SD.exists("/settings.ini");
  if (SD.exists("/settings.ini.bak") && !SD.remove("/settings.ini.bak")) {
    SD.remove("/settings.ini.tmp"); return false;
  }
  if (hadSettings && !SD.rename("/settings.ini", "/settings.ini.bak")) {
    SD.remove("/settings.ini.tmp"); return false;
  }
  if (!SD.rename("/settings.ini.tmp", "/settings.ini")) {
    if (hadSettings) SD.rename("/settings.ini.bak", "/settings.ini");
    SD.remove("/settings.ini.tmp"); return false;
  }
  if (hadSettings) SD.remove("/settings.ini.bak");
  return true;
}
void loadWebSettings() {
  WebSettings loaded = DefaultWebSettings;
  if (readWebSettingsFile("/sd/settings.ini", loaded) ||
      readWebSettingsFile("/sd/settings.ini.bak", loaded)) {
    webSettings = loaded;
    activeFilterCutoffHz = loaded.filterCutoffHz;
    activeRecordIntervalSamples = loaded.recordIntervalSamples;
    return;
  }
  webSettings = loaded;
  activeFilterCutoffHz = loaded.filterCutoffHz;
  activeRecordIntervalSamples = loaded.recordIntervalSamples;
  if (!writeWebSettingsFile(webSettings))
    runtimeLogRecord("event=settings_ini_create_failed\n");
}
void removeEmptyLogs() {
  File dir = SD.open("/logs");
  if (!dir) return;
  File file;
  while ((file = dir.openNextFile())) {
    String name = file.name();
    bool empty = DailyArchive::emptyLog(name.c_str(), file.isDirectory(), file.size());
    file.close();
    if (empty) SD.remove(String("/logs/") + name);
  }
  dir.close();
}
void removeOldLogs() {
  if (!clockReady() || recording || downloads || !totalBytes ||
      (strcmp(sdState, "sd_ready") && strcmp(sdState, "sd_full"))) return;
  int64_t now = utcNow() / 1000000, today = DailyArchive::day(now);
  if (today < 0 || today == lastLogCleanupDay) return;
  DIR* dir = opendir("/sd/logs");
  if (!dir) return;
  bool ok = true;
  unsigned removed = 0;
  for (;;) {
    errno = 0;
    dirent* entry = readdir(dir);
    if (!entry) { if (errno) ok = false; break; }
    if (!LoggerFormat::validLogName(entry->d_name)) continue;
    String path = String("/logs/") + entry->d_name;
    if (path == runtimeLogPath) continue;
    std::string absolute = std::string("/sd") + path.c_str();
    struct stat info;
    if (stat(absolute.c_str(), &info)) { ok = false; continue; }
    if (DailyArchive::expiredLog(entry->d_name, !S_ISREG(info.st_mode), false, info.st_mtime, now)) {
      if (remove(absolute.c_str()) == 0) ++removed;
      else ok = false;
    }
    vTaskDelay(1);
  }
  closedir(dir);
  if (ok) lastLogCleanupDay = today;
  if (removed) {
    if (!strcmp(sdState, "sd_full")) sdState = "sd_ready";
    space();
  }
  if (removed || !ok)
    runtimeLogRecord("event=log_cleanup removed=%u success=%u\n", removed, ok ? 1U : 0U);
}
void recoverArchives() {
  File dir = SD.open("/recordings"), file;
  if (!dir) return;
  while ((file = dir.openNextFile())) {
    String name = file.name(); bool directory = file.isDirectory();
    file.close();
    if (directory || name.length() < 4) continue;
    String base = name.substring(0, name.length() - 4);
    if (!LoggerFormat::validArchiveName(base.c_str())) continue;
    if (name.endsWith(".bak")) {
      if (!DailyArchive::recover(std::string("/sd/recordings/") + base.c_str()))
        runtimeLogRecord("event=archive_recovery_failed name=%s\n", base.c_str());
    } else if (name.endsWith(".tmp")) SD.remove(String("/recordings/") + name);
  }
  dir.close();
}
template<class Visit>
bool closedFiles(int64_t selectedDay, Visit visit) {
  DIR* dir = opendir("/sd/recordings");
  if (!dir) return false;
  bool ok = true;
  while (ok) {
    // Unlike openNextFile(), errno distinguishes an unreadable directory from
    // a completed snapshot. Never publish a partial snapshot and then delete
    // files from a second, more successful directory pass.
    errno = 0;
    dirent* entry = readdir(dir);
    if (!entry) { ok = errno == 0; break; }
    if (!LoggerFormat::validName(entry->d_name)) continue;
    std::string path = std::string("/sd/recordings/") + entry->d_name;
    struct stat info;
    if (stat(path.c_str(), &info)) { ok = false; break; }
    if (S_ISREG(info.st_mode) && currentPath != String("/recordings/") + entry->d_name &&
        DailyArchive::day(info.st_mtime) == selectedDay)
      ok = visit(entry->d_name, path, int64_t(info.st_mtime));
  }
  closedir(dir); return ok;
}
void archiveClosedFiles() {
  if (!clockReady() || recording || downloads || strcmp(sdState, "sd_ready")) return;
  static int64_t previousAttempt = -1;
  int64_t today = DailyArchive::day(utcNow() / 1000000), selectedDay = today, earliest = today;
  File dir = SD.open("/recordings"), file;
  if (!dir) return;
  while ((file = dir.openNextFile())) {
    int64_t date = DailyArchive::day(file.getLastWrite());
    if (!file.isDirectory() && LoggerFormat::validName(file.name()) && date >= 0 && date < today) {
      if (date < earliest) earliest = date;
      if (date > previousAttempt && date < selectedDay) selectedDay = date;
    }
    file.close();
  }
  dir.close();
  if (selectedDay == today) selectedDay = earliest;
  if (selectedDay >= today) return;
  previousAttempt = selectedDay; // One damaged/oversized day must not block other days.
  time_t seconds = time_t(selectedDay * 86400); tm utc = {};
  if (!gmtime_r(&seconds, &utc)) return;
  char name[32]; strftime(name, sizeof(name), "%Y-%m-%d.tar", &utc);
  DailyArchive::progress() = [] {
    // Keep the idle task/watchdog serviced even for multi-gigabyte days.
    static unsigned blocks = 0;
    if (++blocks % 16 == 0) vTaskDelay(1);
  };
  bool ok = DailyArchive::create(std::string("/sd/recordings/") + name, [&](auto visit) {
    return closedFiles(selectedDay, visit);
  });
  runtimeLogRecord("event=daily_archive name=%s success=%u\n", name, ok ? 1U : 0U);
  space();
}
struct SdBackend {
  void endCard() { SD.end(); }
  void endBus() { sdSpi.end(); }
  bool beginBus() { return sdSpi.begin(SD_SCK, SD_MISO, SD_MOSI, SD_CS); }
  bool beginCard(uint32_t hz, bool format) { return SD.begin(SD_CS, sdSpi, hz, "/sd", 8, format); }
  bool hasCard() { return SD.cardType() != CARD_NONE; }
  SdMount::Filesystem filesystem() {
    FATFS* fs = nullptr; DWORD freeClusters;
    FRESULT result = f_getfree("0:", &freeClusters, &fs);
    return {int(result), fs != nullptr, fs && fs->fs_type == FS_FAT32};
  }
  bool probe() { uint8_t sector[512]; return SD.readRAW(sector, 0); }
  bool ensureDirectory() { return SD.exists("/recordings") || SD.mkdir("/recordings"); }
  void waitRetry() { vTaskDelay(pdMS_TO_TICKS(50)); }
  void publish(const SdMount::Report& report) {
    portENTER_CRITICAL(&sdReportMux); sdReport = report; portEXIT_CRITICAL(&sdReportMux);
  }
};
void mount() {
  if (runtimeLog) { fflush(runtimeLog); fclose(runtimeLog); runtimeLog = nullptr; }
  webSettings = DefaultWebSettings;
  activeFilterCutoffHz = DefaultWebSettings.filterCutoffHz;
  activeRecordIntervalSamples = DefaultWebSettings.recordIntervalSamples;
  lastLogCleanupDay = -1;
  totalBytes = usedBytes = 0;
  SdBackend backend;
  SdMount::Report report = SdMount::detect(backend, SD_HZ);
  sdState = SdMount::state(report.failure);
  runtimeLogRecord("event=sd_mount stage=%s attempts=%u spi_hz=%u fatfs=%d result=%s\n",
    SdMount::stepName(report.step), unsigned(report.attempts), unsigned(report.hz), report.fatfs, sdState);
  if (report.failure != SdMount::Failure::None) return;
  recoverArchives();
  removeEmptyLogs();
  space();
  openRuntimeLog();
  loadWebSettings();
  runtimeLogRecord("event=sd_ready total_bytes=%llu used_bytes=%llu\n", (unsigned long long)totalBytes, (unsigned long long)usedBytes);
}
void fail() {
  accepting = false; space();
  bool full = totalBytes && usedBytes + 65536 >= totalBytes;
  recordState = full ? "record_full" : "record_error"; sdState = full ? "sd_full" : "sd_error";
  runtimeLogRecord("event=record_error path=%s\n", currentPath.c_str());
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
  if (closed) {
    // FAT timestamps have two-second resolution. Explicitly stamp closure,
    // including size-split parts; never group by the recording's start name.
    time_t seconds = clockReady() ? time_t(utcNow() / 1000000) : time_t(315532800);
    utimbuf times = {seconds, seconds};
    if (utime(("/sd" + currentPath).c_str(), &times))
      runtimeLogRecord("event=close_timestamp_failed path=%s\n", currentPath.c_str());
  }
  return closed;
}
bool openPart() {
  // Never append to an existing file, even after reset or a clock adjustment.
  do {
    currentPath = "/recordings/" + baseName + "_" + String(part++) + ".csv";
  } while (SD.exists(currentPath));
  recording = fopen(("/sd" + currentPath).c_str(), "wb"); recordingBytes = 0;
  if (!recording) { fail(); return false; }
  char header[2560];
  int n = snprintf(header, sizeof(header),
    "# magic=ACC4_RAW_CSV_V6\n# start_unix_us=%lld\n# clock_synchronized=%u\n"
    "# boot_id=%08lx\n# part=%u\n# sensors=4\n# axes=3\n# sensor_order=Port1,Port2,Port3,Port4\n"
    "# active_sensor_mask=%u\n# missing_sensor_values=empty\n"
    "# sample_rate_hz=%u\n# range_g=16\n# scale_g_per_lsb=0.0039\n# scale_m_s2_per_lsb=%.9f\n"
    "# recording_interval_samples=%u\n# recording_sample_rate_hz=%.6f\n"
    "# unit=int16_lsb\n# dynamic_unit=m_s2\n# dynamic_definition=raw_minus_gravity_first_order_low_pass\n"
    "# gravity_filter_cutoff_hz=%u\n# gravity_filter_alpha=1-exp(-2*pi*cutoff_hz*actual_dt_s)\n# startup_stationary_samples=800\n"
    "# angle_unit=degrees\n# angle_definition=atan2(axis,sqrt(other_axes_squared_sum))_from_estimated_gravity\n"
    "# relative_origin_esp_us=%llu\n"
    "# flags=bit1:fifo_overrun;bit2:timestamp_estimated\n"
    "# grouping=independent_sensor_fifos;see_per_sensor_timestamps\n"
    "# calendar_time=UTC;date=DD.MM.YYYY;time=HH:MM:SS:fff;unsynchronized=empty\n"
    "date_utc,time_utc,relative_us,Port1_X,Port1_Y,Port1_Z,Port2_X,Port2_Y,Port2_Z,Port3_X,Port3_Y,Port3_Z,Port4_X,Port4_Y,Port4_Z,"
    "Port1_X_dynamic_m_s2,Port1_Y_dynamic_m_s2,Port1_Z_dynamic_m_s2,Port2_X_dynamic_m_s2,Port2_Y_dynamic_m_s2,Port2_Z_dynamic_m_s2,"
    "Port3_X_dynamic_m_s2,Port3_Y_dynamic_m_s2,Port3_Z_dynamic_m_s2,Port4_X_dynamic_m_s2,Port4_Y_dynamic_m_s2,Port4_Z_dynamic_m_s2,"
    "Port1_us,Port1_flags,Port2_us,Port2_flags,Port3_us,Port3_flags,Port4_us,Port4_flags,lost_samples,fifo_flagged_samples,"
    "Port1_X_angle_deg,Port1_Y_angle_deg,Port1_Z_angle_deg,Port2_X_angle_deg,Port2_Y_angle_deg,Port2_Z_angle_deg,"
    "Port3_X_angle_deg,Port3_Y_angle_deg,Port3_Z_angle_deg,Port4_X_angle_deg,Port4_Y_angle_deg,Port4_Z_angle_deg,"
    "Port1_X_raw_m_s2,Port1_Y_raw_m_s2,Port1_Z_raw_m_s2,Port2_X_raw_m_s2,Port2_Y_raw_m_s2,Port2_Z_raw_m_s2,"
    "Port3_X_raw_m_s2,Port3_Y_raw_m_s2,Port3_Z_raw_m_s2,Port4_X_raw_m_s2,Port4_Y_raw_m_s2,Port4_Z_raw_m_s2\n",
    (long long)startUtc, startUtc != 0, (unsigned long)bootId, part - 1, unsigned(assembler.activeMask), unsigned(SAMPLE_RATE_HZ),
    double(ACCELERATION_SCALE), unsigned(webSettings.recordIntervalSamples),
    double(SAMPLE_RATE_HZ) / webSettings.recordIntervalSamples,
    unsigned(webSettings.filterCutoffHz), (unsigned long long)origin);
  if (n <= 0 || size_t(n) >= sizeof(header) || fwrite(header, 1, n, recording) != size_t(n)) { fail(); return false; }
  recordingBytes += n;
  return flushRecording();
}
void start() {
  if (recording || hostPresent()) return;
  uint8_t active = mask();
  if (strcmp(sdState, "sd_ready") || !active) { recordState = !active ? "sensors_missing" : "record_error"; return; }
  xQueueReset(queue); buffered = 0;
  assembler.configure(active); lost = 0; fifoFlagged = 0;
  recordingDecimator.configure(webSettings.recordIntervalSamples);
  origin = esp_timer_get_time(); startUtc = clockReady() ? utcNow() : 0;
  char name[96];
  if (startUtc) {
    time_t seconds = startUtc / 1000000; tm utc; gmtime_r(&seconds, &utc);
    strftime(name, sizeof(name), "%Y-%m-%d_%H-%M-%S", &utc);
  } else snprintf(name, sizeof(name), "unsynced_%08lx_%llu", (unsigned long)bootId, (unsigned long long)origin);
  baseName = String(name) + "_s" + String(++sessionNumber); part = 0;
  if (openPart()) {
    accepting = true; recordState = "recording";
    runtimeLogRecord("event=record_start path=%s sensors=%02x unix_us=%lld\n",
      currentPath.c_str(), active, (long long)startUtc);
  }
}
void consume(const Sample& s) {
  if (s.us < origin) return;
  if (!recordingDecimator.keep(s.sensor, s.sensorSampleIndex)) return;
  Sample row[4]; uint32_t discarded = 0;
  bool complete = assembler.push(s, row, discarded); lost += discarded;
  if (!complete) return;
  char line[1536]; size_t n = LoggerFormat::row(line, sizeof(line), row, origin, lost, fifoFlagged, assembler.activeMask, startUtc);
  if (!n) { lost += assembler.sensorCount(); return; }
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
  runtimeLogRecord("event=record_stop lost=%lu fifo=%lu\n",
    (unsigned long)lost.load(), (unsigned long)fifoFlagged.load());
  buffered = 0; currentPath = "";
  if (!strcmp(recordState, "recording")) recordState = "idle";
  space();
}
void writer(void*) {
  xSemaphoreTake(disk, portMAX_DELAY); mount(); mounting = false; xSemaphoreGive(disk);
  uint64_t lastFlush = esp_timer_get_time(), lastProbe = lastFlush, lastLogFlush = lastFlush, lastArchive = 0;
  for (;;) {
    xSemaphoreTake(disk, portMAX_DELAY);
    uint64_t logNow = esp_timer_get_time();
    if (logNow - lastLogFlush >= 1000000) rotateRuntimeLog();
    writeRuntimeLogQueue();
    bool stop = stopRequested.exchange(false);
    if (currentPath.length() && (stop || hostPresent() || (mask() & assembler.activeMask) != assembler.activeMask || !accepting)) finish();
    // Keep requests queued while a recording/download still owns the card.
    if (!recording && !downloads && remountRequested.exchange(false)) {
      mounting = true; mount(); mounting = false;
    }
    if (startRequested.exchange(false)) start();
    Sample s;
    for (int i = 0; i < 128 && recording && accepting && !strcmp(recordState, "recording") && xQueueReceive(queue, &s, 0) == pdTRUE; ++i) consume(s);
    uint64_t now = esp_timer_get_time();
    if (!recording && !downloads && (!lastArchive || now - lastArchive >= 60000000)) {
      removeOldLogs();
      archiveClosedFiles();
      lastArchive = now;
    }
    if (now - lastLogFlush >= 1000000) {
      if (runtimeLog) flushRuntimeLog();
      lastLogFlush = now;
    }
    if (totalBytes && !hostPresent() && now - lastProbe >= 5000000) {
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
bool logFolder(httpd_req_t* r, bool& logs) {
  String folder = query(r, "folder");
  if (!folder.length() || folder == "recordings") { logs = false; return true; }
  if (folder == "logs") { logs = true; return true; }
  return false;
}
bool validFolderName(const String& name, bool logs) {
  return logs ? LoggerFormat::validLogName(name.c_str()) : LoggerFormat::validRecordingName(name.c_str());
}
bool parseInteger(const String& text, long& result) {
  if (!text.length()) return false;
  char* end = nullptr;
  long value = strtol(text.c_str(), &end, 10);
  if (end == text.c_str() || *end) return false;
  result = value;
  return true;
}
bool diskLock(httpd_req_t* r) {
  if (xSemaphoreTake(disk, pdMS_TO_TICKS(100)) == pdTRUE) return true;
  error(r, "503 Service Unavailable", "busy"); return false;
}
String sdDiagnosticsJson() {
  portENTER_CRITICAL(&sdReportMux); const SdMount::Report report = sdReport; portEXIT_CRITICAL(&sdReportMux);
  return String("\"sd_attempts\":") + String(report.attempts) + ",\"sd_spi_hz\":" + String(report.hz) +
    ",\"sd_step\":\"" + SdMount::stepName(report.step) + "\",\"sd_fatfs_result\":" + String(report.fatfs);
}
String systemUsageJson() {
  const ResourceStats::Snapshot sample = SystemUsage::snapshot();
  const uint64_t now = uint64_t(esp_timer_get_time());
  const bool fresh = sample.sampledUs && now >= sample.sampledUs && now - sample.sampledUs <= 2500000;
  const float ram = ResourceStats::usedPercent(sample.ramTotal, sample.ramFree);
  const float psram = ResourceStats::usedPercent(sample.psramTotal, sample.psramFree);
  String out = "{\"sample_age_ms\":" + (sample.sampledUs && now >= sample.sampledUs ? String((unsigned long long)((now - sample.sampledUs) / 1000)) : String("null"));
  out += ",\"cpu_load_pct\":[" + (fresh && sample.cpuValid ? String(sample.cpu[0], 1) : String("null")) + "," +
    (fresh && sample.cpuValid ? String(sample.cpu[1], 1) : String("null")) + "]";
  out += ",\"ram_used_pct\":" + (fresh && ram >= 0 ? String(ram, 1) : String("null"));
  out += ",\"psram_used_pct\":" + (fresh && psram >= 0 ? String(psram, 1) : String("null"));
  return out + "}";
}
esp_err_t statusHandler(httpd_req_t* r) {
  const String system = systemUsageJson();
  const String diagnostics = sdDiagnosticsJson();
  // Card detection can take seconds with a missing/miswired card. Polling
  // during that operation must not turn a successful mount request into busy.
  if (mounting || remountRequested)
    return json(r, "{\"mounting\":true,\"sample_rate_hz\":" + String(unsigned(SAMPLE_RATE_HZ)) + ",\"system\":" + system + "," + diagnostics + "}");
  if (xSemaphoreTake(disk, pdMS_TO_TICKS(100)) != pdTRUE) {
    if (mounting || remountRequested)
      return json(r, "{\"mounting\":true,\"sample_rate_hz\":" + String(unsigned(SAMPLE_RATE_HZ)) + ",\"system\":" + system + "," + diagnostics + "}");
    return error(r, "503 Service Unavailable", "busy");
  }
  String out = "{\"sd\":\"" + String(sdState) + "\",\"state\":\"" + recordState + "\",\"recording\":" + (accepting ? "true" : "false") +
    ",\"path\":\"" + currentPath + "\",\"total\":" + String((unsigned long long)totalBytes) + ",\"used\":" + String((unsigned long long)usedBytes) +
    ",\"lost\":" + String(lost.load()) + ",\"fifo\":" + String(fifoFlagged.load()) + ",\"sensors\":" + String(mask()) +
    ",\"sensor_detection\":" + (sensorDetectionInProgress() ? "true" : "false") +
    ",\"synced\":" + (clockReady() ? "true" : "false") +
    ",\"sample_rate_hz\":" + String(unsigned(SAMPLE_RATE_HZ)) +
    ",\"unix_ms\":" + String((long long)(utcNow() / 1000)) + ",\"system\":" + system + "," + diagnostics + "}";
  xSemaphoreGive(disk); return json(r, out);
}
esp_err_t liveHandler(httpd_req_t* r) {
  uint32_t after = strtoul(query(r, "after").c_str(), nullptr, 10);
  portENTER_CRITICAL(&mux); WebLive::Window window = liveHistory.window(after); portEXIT_CRITICAL(&mux);
  httpd_resp_set_hdr(r, "Cache-Control", "no-store");
  if (query(r, "format") == "bin") {
    const size_t capacity = WebLive::HeaderBytes + window.count * WebLive::RecordBytes;
    auto* memory = static_cast<uint8_t*>(heap_caps_malloc(capacity, MALLOC_CAP_SPIRAM | MALLOC_CAP_8BIT));
    if (!memory) memory = static_cast<uint8_t*>(heap_caps_malloc(capacity, MALLOC_CAP_INTERNAL | MALLOC_CAP_8BIT));
    std::unique_ptr<uint8_t, decltype(&heap_caps_free)> payload(memory, heap_caps_free);
    if (!payload) return error(r, "503 Service Unavailable", "busy");
    uint16_t count = 0; bool gap = window.gap;
    for (uint32_t pos = window.begin; pos != window.next; ++pos) {
      WebLive::Entry entry;
      portENTER_CRITICAL(&mux); bool valid = liveHistory.copy(pos, entry); portEXIT_CRITICAL(&mux);
      if (!valid) { gap = true; continue; }
      WebLive::encode(payload.get() + WebLive::HeaderBytes + count++ * WebLive::RecordBytes, entry);
    }
    WebLive::header(payload.get(), bootId, window, count, SAMPLE_RATE_HZ, gap);
    httpd_resp_set_type(r, "application/octet-stream");
    return httpd_resp_send(r, reinterpret_cast<const char*>(payload.get()), WebLive::HeaderBytes + count * WebLive::RecordBytes);
  }
  // Retain the JSON endpoint for existing clients, using the same paged cursor.
  httpd_resp_set_type(r, "application/json");
  String intro = "{\"boot_id\":" + String(bootId) + ",\"next\":" + String(window.next) + ",\"gap\":" + (window.gap ? "true" : "false") +
    ",\"more\":" + (window.more ? "true" : "false") + ",\"samples\":[";
  if (httpd_resp_send_chunk(r, intro.c_str(), intro.length()) != ESP_OK) return ESP_FAIL;
  char batch[2048]; size_t used = 0; bool first = true;
  for (uint32_t pos = window.begin; pos != window.next; ++pos) {
    WebLive::Entry entry;
    portENTER_CRITICAL(&mux); bool valid = liveHistory.copy(pos, entry); portEXIT_CRITICAL(&mux);
    if (!valid) continue;
    char point[384];
    int n = snprintf(point, sizeof(point),
      "%s[%lu,%u,%llu,%.9f,%.9f,%.9f,%u,%.9f,%.9f,%.9f]", first ? "" : ",",
      (unsigned long)entry.sequence, entry.sensor, (unsigned long long)entry.us,
      double(entry.dynamic[0]), double(entry.dynamic[1]), double(entry.dynamic[2]), entry.flags,
      double(entry.angles[0]), double(entry.angles[1]), double(entry.angles[2]));
    if (n <= 0 || size_t(n) >= sizeof(point)) return ESP_FAIL;
    if (used + size_t(n) > sizeof(batch)) {
      if (httpd_resp_send_chunk(r, batch, used) != ESP_OK) return ESP_FAIL;
      used = 0;
    }
    memcpy(batch + used, point, size_t(n)); used += size_t(n); first = false;
  }
  if (used && httpd_resp_send_chunk(r, batch, used) != ESP_OK) return ESP_FAIL;
  httpd_resp_send_chunk(r, "]}", 2); return httpd_resp_send_chunk(r, nullptr, 0);
}

esp_err_t filesHandler(httpd_req_t* r) {
  bool logs;
  if (!logFolder(r, logs)) return error(r, "400 Bad Request", "invalid_file");
  if (!diskLock(r)) return ESP_OK;
  if (!totalBytes) { xSemaphoreGive(disk); return error(r, "503 Service Unavailable", "sd_missing"); }
  unsigned offset = strtoul(query(r, "offset").c_str(), nullptr, 10), total = 0;
  String directory = logs ? "/logs" : "/recordings";
  File dir = SD.open(directory);
  if (!dir || !dir.isDirectory()) {
    dir.close(); xSemaphoreGive(disk); return error(r, "500 Internal Server Error", "sd_error");
  }
  File file;
  // Count first, then allocate metadata in PSRAM so sorting all pages does not
  // consume the internal RAM needed by Wi-Fi and the HTTP server.
  while ((file = dir.openNextFile())) {
    const char* name = file.name();
    if (!file.isDirectory() && validFolderName(name, logs)) ++total;
    file.close();
  }
  dir.close();
  std::unique_ptr<FileListing::Entry, decltype(&heap_caps_free)> entries(
    total ? static_cast<FileListing::Entry*>(heap_caps_calloc(total, sizeof(FileListing::Entry), MALLOC_CAP_SPIRAM | MALLOC_CAP_8BIT)) : nullptr,
    &heap_caps_free);
  if (total && !entries) { xSemaphoreGive(disk); return error(r, "503 Service Unavailable", "busy"); }
  dir = SD.open(directory);
  if (!dir || !dir.isDirectory()) {
    dir.close(); xSemaphoreGive(disk); return error(r, "500 Internal Server Error", "sd_error");
  }
  unsigned used = 0;
  while (used < total && (file = dir.openNextFile())) {
    const char* name = file.name();
    if (!file.isDirectory() && validFolderName(name, logs)) {
      FileListing::Entry& entry = entries.get()[used++];
      snprintf(entry.name, sizeof(entry.name), "%s", name);
      entry.size = file.size(); entry.modified = file.getLastWrite();
      entry.date = FileListing::dateKey(entry.name, entry.modified);
    }
    file.close();
  }
  dir.close(); FileListing::sort(entries.get(), used);
  String out = "{\"files\":[";
  unsigned count = offset < used ? (std::min)(32U, used - offset) : 0;
  for (unsigned i = 0; i < count; ++i) {
    const FileListing::Entry& entry = entries.get()[offset + i];
    if (i) out += ',';
    out += "{\"name\":\"" + String(entry.name) + "\",\"size\":" + String((unsigned long long)entry.size) +
      ",\"unix_s\":" + String((long long)entry.modified) +
      ",\"active\":" + ((logs ? runtimeLogPath : currentPath) == directory + "/" + entry.name ? "true" : "false") + "}";
  }
  out += "],\"next\":" + String(offset < used && count < used - offset ? offset + count : 0) + "}";
  xSemaphoreGive(disk); return json(r, out);
}
esp_err_t settingsHandler(httpd_req_t* r) {
  if (!diskLock(r)) return ESP_OK;
  String out = "{\"window_seconds\":" + String(webSettings.windowSeconds) +
    ",\"auto_y_axis\":" + (webSettings.autoYAxis ? "true" : "false") +
    ",\"y_limit_milli\":" + String(webSettings.yLimitMilli) +
    ",\"chart_mode\":" + (webSettings.showAngles ? "1" : "0") +
    ",\"filter_hz\":" + String(unsigned(webSettings.filterCutoffHz)) +
    ",\"record_interval_samples\":" + String(unsigned(webSettings.recordIntervalSamples)) +
    ",\"axis_x\":" + (webSettings.axesMask & 1 ? "true" : "false") +
    ",\"axis_y\":" + (webSettings.axesMask & 2 ? "true" : "false") +
    ",\"axis_z\":" + (webSettings.axesMask & 4 ? "true" : "false") + "}";
  xSemaphoreGive(disk);
  return json(r, out);
}
struct Download {
  httpd_req_t* request;
  File file;
  uint64_t size;
  char name[96];
};
void transfer(void* arg) {
  Download* d = static_cast<Download*>(arg);
  httpd_resp_set_type(d->request, "application/octet-stream");
  char disposition[128];
  snprintf(disposition, sizeof(disposition), "attachment; filename=\"%s\"", d->name);
  httpd_resp_set_hdr(d->request, "Content-Disposition", disposition);
  char buffer[4096];
  uint64_t remaining = d->size;
  bool ok = true, completed = false;
  while (remaining && serving && !hostPresent()) {
    size_t take = remaining < sizeof(buffer) ? size_t(remaining) : sizeof(buffer);
    xSemaphoreTake(disk, portMAX_DELAY);
    int n = d->file.read(reinterpret_cast<uint8_t*>(buffer), take);
    xSemaphoreGive(disk);
    if (n <= 0 || uint64_t(n) > remaining) { ok = false; break; }
    remaining -= uint64_t(n);
    if (httpd_resp_send_chunk(d->request, buffer, n) != ESP_OK) { ok = false; break; }
    vTaskDelay(1);
  }
  if (ok && !remaining && serving && !hostPresent())
    completed = httpd_resp_send_chunk(d->request, nullptr, 0) == ESP_OK;
  int socket = httpd_req_to_sockfd(d->request);
  xSemaphoreTake(disk, portMAX_DELAY); d->file.close(); xSemaphoreGive(disk);
  httpd_req_async_handler_complete(d->request);
  if (!completed) httpd_sess_trigger_close(http, socket);
  delete d; --downloads; vTaskDelete(nullptr);
}
esp_err_t downloadHandler(httpd_req_t* r) {
  bool logs;
  if (!logFolder(r, logs)) return error(r, "400 Bad Request", "invalid_file");
  String name = query(r, "name");
  if (!validFolderName(name, logs)) return error(r, "400 Bad Request", "invalid_file");
  if (downloads >= 2) return error(r, "503 Service Unavailable", "busy");
  if (!diskLock(r)) return ESP_OK;
  String path = String(logs ? "/logs/" : "/recordings/") + name;
  if (path == (logs ? runtimeLogPath : currentPath)) { xSemaphoreGive(disk); return error(r, "409 Conflict", "active_file"); }
  File file = SD.open(path, FILE_READ);
  uint64_t size = file ? file.size() : 0;
  if (file) ++downloads; // Reserve under disk lock, also excluding remounts.
  xSemaphoreGive(disk);
  if (!file) return error(r, "404 Not Found", "invalid_file");
  auto* d = new (std::nothrow) Download;
  if (!d) { xSemaphoreTake(disk, portMAX_DELAY); file.close(); --downloads; xSemaphoreGive(disk); return error(r, "503 Service Unavailable", "busy"); }
  d->file = file;
  d->size = size;
  memcpy(d->name, name.c_str(), name.length() + 1);
  if (httpd_req_async_handler_begin(r, &d->request) != ESP_OK) {
    xSemaphoreTake(disk, portMAX_DELAY); d->file.close(); --downloads; xSemaphoreGive(disk); delete d; return ESP_FAIL;
  }
  if (xTaskCreatePinnedToCore(transfer, "SD-download", 8192, d, 1, nullptr, 0) != pdPASS) {
    error(d->request, "503 Service Unavailable", "busy"); httpd_req_async_handler_complete(d->request);
    xSemaphoreTake(disk, portMAX_DELAY); d->file.close(); xSemaphoreGive(disk); delete d; --downloads;
  }
  return ESP_OK;
}
struct ArchiveDownload {
  httpd_req_t* request;
  unsigned count;
  bool logs;
  char names[ArchiveFormat::MaxFiles][ArchiveFormat::NameSize];
};
void archiveTransfer(void* arg) {
  auto* d = static_cast<ArchiveDownload*>(arg);
  httpd_resp_set_type(d->request, "application/x-tar");
  httpd_resp_set_hdr(d->request, "Content-Disposition", d->logs
    ? "attachment; filename=\"logs.tar\"" : "attachment; filename=\"recordings.tar\"");
  char buffer[4096], block[ArchiveFormat::BlockSize] = {};
  bool ok = true, completed = false;
  for (unsigned i = 0; ok && i < d->count; ++i) {
    if (!serving || hostPresent()) break;
    xSemaphoreTake(disk, portMAX_DELAY);
    File file = SD.open(String(d->logs ? "/logs/" : "/recordings/") + d->names[i], FILE_READ);
    uint64_t remaining = file ? file.size() : 0, size = remaining;
    ok = file && ArchiveFormat::header(block, d->names[i], size, file.getLastWrite());
    xSemaphoreGive(disk);
    if (ok) ok = httpd_resp_send_chunk(d->request, block, sizeof(block)) == ESP_OK;
    while (ok && remaining) {
      if (!serving || hostPresent()) { ok = false; break; }
      size_t take = remaining < sizeof(buffer) ? size_t(remaining) : sizeof(buffer);
      xSemaphoreTake(disk, portMAX_DELAY);
      int n = file.read(reinterpret_cast<uint8_t*>(buffer), take);
      xSemaphoreGive(disk);
      if (n <= 0) { ok = false; break; }
      remaining -= n;
      ok = httpd_resp_send_chunk(d->request, buffer, n) == ESP_OK;
      vTaskDelay(1);
    }
    xSemaphoreTake(disk, portMAX_DELAY); file.close(); xSemaphoreGive(disk);
    memset(block, 0, sizeof(block));
    size_t padding = ArchiveFormat::padding(size);
    if (ok && padding) ok = httpd_resp_send_chunk(d->request, block, padding) == ESP_OK;
  }
  if (ok && serving && !hostPresent()) {
    memset(block, 0, sizeof(block));
    ok = httpd_resp_send_chunk(d->request, block, sizeof(block)) == ESP_OK &&
      httpd_resp_send_chunk(d->request, block, sizeof(block)) == ESP_OK;
    if (ok) completed = httpd_resp_send_chunk(d->request, nullptr, 0) == ESP_OK;
  }
  // On a failed read/connection, leave the chunked response incomplete so the
  // browser cannot mistake a truncated archive for a successful download.
  int socket = httpd_req_to_sockfd(d->request);
  httpd_req_async_handler_complete(d->request);
  if (!completed) httpd_sess_trigger_close(http, socket);
  delete d; --downloads; vTaskDelete(nullptr);
}
esp_err_t archiveHandler(httpd_req_t* r) {
  if (hostPresent()) return error(r, "409 Conflict", "usb_active");
  bool logs;
  if (!logFolder(r, logs)) return error(r, "400 Bad Request", "invalid_file");
  constexpr size_t MaxBody = 6 + ArchiveFormat::MaxFiles * ArchiveFormat::NameSize + 2;
  if (r->content_len <= 6 || size_t(r->content_len) > MaxBody) return error(r, "400 Bad Request", "invalid_file");
  auto* d = new (std::nothrow) ArchiveDownload;
  if (!d) return error(r, "503 Service Unavailable", "busy");
  char body[MaxBody]; size_t received = 0;
  while (received < size_t(r->content_len)) {
    int n = httpd_req_recv(r, body + received, r->content_len - received);
    if (n <= 0) { delete d; return error(r, "400 Bad Request", "invalid_request"); }
    received += n;
  }
  d->count = ArchiveFormat::selection(body, received, d->names);
  if (!d->count) { delete d; return error(r, "400 Bad Request", "invalid_file"); }
  d->logs = logs;
  if (!diskLock(r)) { delete d; return ESP_OK; }
  const char* failure = downloads >= 2 ? "busy" : nullptr;
  for (unsigned i = 0; !failure && i < d->count; ++i) {
    if (!validFolderName(String(d->names[i]), logs)) { failure = "invalid_file"; break; }
    String path = String(logs ? "/logs/" : "/recordings/") + d->names[i];
    if (path == (logs ? runtimeLogPath : currentPath)) { failure = "active_file"; break; }
    File file = SD.open(path, FILE_READ);
    if (!file || file.isDirectory()) failure = "invalid_file";
    file.close();
  }
  if (!failure) ++downloads; // Protect all selected files from deletion/remount.
  xSemaphoreGive(disk);
  if (failure) { delete d; return error(r, "409 Conflict", failure); }
  if (httpd_req_async_handler_begin(r, &d->request) != ESP_OK) { delete d; --downloads; return ESP_FAIL; }
  if (xTaskCreatePinnedToCore(archiveTransfer, "SD-archive", 8192, d, 1, nullptr, 0) != pdPASS) {
    error(d->request, "503 Service Unavailable", "busy"); httpd_req_async_handler_complete(d->request); delete d; --downloads;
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
  if (command == "detect_accelerometers") {
    if (!diskLock(r)) return ESP_OK;
    bool alreadyRunning = sensorDetectionInProgress();
    bool blocked = !alreadyRunning && (recording || accepting || downloads || startRequested || mounting || remountRequested);
    bool requested = alreadyRunning || (!blocked && requestSensorDetection());
    xSemaphoreGive(disk);
    if (blocked) return error(r, "409 Conflict", "busy");
    if (!requested) return error(r, "409 Conflict", "busy");
  } else if (command == "settings") {
    long window, autoYAxis, limitMilli, chartMode, axisX, axisY, axisZ;
    if (!parseInteger(query(r, "window_seconds"), window) ||
        (window != 1 && window != 5 && window != 10 && window != 30 && window != 60) ||
        !parseInteger(query(r, "auto_y_axis"), autoYAxis) || (autoYAxis != 0 && autoYAxis != 1) ||
        !parseInteger(query(r, "y_limit_milli"), limitMilli) || limitMilli < 10 || limitMilli > 100000000 ||
        !parseInteger(query(r, "chart_mode"), chartMode) || (chartMode != 0 && chartMode != 1) ||
        !parseInteger(query(r, "axis_x"), axisX) || (axisX != 0 && axisX != 1) ||
        !parseInteger(query(r, "axis_y"), axisY) || (axisY != 0 && axisY != 1) ||
        !parseInteger(query(r, "axis_z"), axisZ) || (axisZ != 0 && axisZ != 1))
      return error(r, "400 Bad Request", "invalid_request");
    if (!diskLock(r)) return ESP_OK;
    if (strcmp(sdState, "sd_ready")) {
      const char* failure = sdState;
      xSemaphoreGive(disk);
      return error(r, "503 Service Unavailable", failure);
    }
    WebSettings updated = {unsigned(window), autoYAxis != 0, uint32_t(limitMilli), chartMode != 0,
      uint8_t((axisX ? 1 : 0) | (axisY ? 2 : 0) | (axisZ ? 4 : 0)),
      webSettings.filterCutoffHz, webSettings.recordIntervalSamples};
    if (!writeWebSettingsFile(updated)) {
      xSemaphoreGive(disk);
      runtimeLogRecord("event=settings_ini_write_failed\n");
      return error(r, "500 Internal Server Error", "sd_error");
    }
    webSettings = updated;
    xSemaphoreGive(disk);
    runtimeLogRecord("event=settings_saved\n");
  } else if (command == "filter") {
    long cutoff;
    if (!parseInteger(query(r, "filter_hz"), cutoff) || cutoff < 1 || cutoff > 399)
      return error(r, "400 Bad Request", "invalid_request");
    if (!diskLock(r)) return ESP_OK;
    if (strcmp(sdState, "sd_ready")) {
      const char* failure = sdState;
      xSemaphoreGive(disk);
      return error(r, "503 Service Unavailable", failure);
    }
    if (recording || accepting || startRequested || mounting || remountRequested) {
      xSemaphoreGive(disk);
      return error(r, "409 Conflict", "busy");
    }
    WebSettings updated = webSettings;
    updated.filterCutoffHz = uint16_t(cutoff);
    if (!writeWebSettingsFile(updated)) {
      xSemaphoreGive(disk);
      runtimeLogRecord("event=settings_ini_write_failed\n");
      return error(r, "500 Internal Server Error", "sd_error");
    }
    webSettings = updated;
    activeFilterCutoffHz = updated.filterCutoffHz;
    xSemaphoreGive(disk);
    runtimeLogRecord("event=filter_saved cutoff_hz=%u\n", unsigned(cutoff));
  } else if (command == "record_interval") {
    long interval;
    if (!parseInteger(query(r, "interval_samples"), interval) || interval < 1 || interval > 1000)
      return error(r, "400 Bad Request", "invalid_request");
    if (!diskLock(r)) return ESP_OK;
    if (strcmp(sdState, "sd_ready")) {
      const char* failure = sdState;
      xSemaphoreGive(disk);
      return error(r, "503 Service Unavailable", failure);
    }
    if (recording || accepting || startRequested || mounting || remountRequested) {
      xSemaphoreGive(disk);
      return error(r, "409 Conflict", "busy");
    }
    WebSettings updated = webSettings;
    updated.recordIntervalSamples = uint16_t(interval);
    if (!writeWebSettingsFile(updated)) {
      xSemaphoreGive(disk);
      runtimeLogRecord("event=settings_ini_write_failed\n");
      return error(r, "500 Internal Server Error", "sd_error");
    }
    webSettings = updated;
    activeRecordIntervalSamples = updated.recordIntervalSamples;
    xSemaphoreGive(disk);
    runtimeLogRecord("event=record_interval_saved samples=%u\n", unsigned(interval));
  } else if (command == "time") {
    String value = query(r, "ms");
    if (value.length() < 12 || value.length() > 15) return error(r, "400 Bad Request", "invalid_time");
    for (size_t i = 0; i < value.length(); ++i) if (!isDigit(value[i])) return error(r, "400 Bad Request", "invalid_time");
    int64_t ms = strtoll(value.c_str(), nullptr, 10);
    if (ms < 946684800000LL || ms > 253402300799999LL) return error(r, "400 Bad Request", "invalid_time");
    if (query(r, "if_unsynced") != "1" || !clockReady()) setUtc(ms * 1000);
  } else if (command == "start") {
    if (!diskLock(r)) return ESP_OK;
    if (sensorDetectionInProgress()) { xSemaphoreGive(disk); return error(r, "409 Conflict", "busy"); }
    bool ready = !strcmp(sdState, "sd_ready") && mask() != 0;
    if (!ready) { xSemaphoreGive(disk); return error(r, "409 Conflict", mask() ? "record_error" : "sensors_missing"); }
    startRequested = true;
    xSemaphoreGive(disk);
  } else if (command == "stop") { startRequested = false; accepting = false; stopRequested = true; }
  else if (command == "mount") {
    // Repeated clicks during detection join the operation already in progress.
    if (mounting || remountRequested) return json(r, "{\"ok\":true}");
    if (!diskLock(r)) return ESP_OK;
    bool inUse = recording || downloads || startRequested || sensorDetectionInProgress();
    if (!inUse) remountRequested = true;
    xSemaphoreGive(disk);
    if (inUse) return error(r, "409 Conflict", "busy");
  }
  else if (command == "delete") {
    bool logs;
    if (!logFolder(r, logs)) return error(r, "400 Bad Request", "invalid_file");
    String name = query(r, "name");
    if (!validFolderName(name, logs)) return error(r, "400 Bad Request", "invalid_file");
    if (!diskLock(r)) return ESP_OK;
    String path = String(logs ? "/logs/" : "/recordings/") + name;
    if (path == (logs ? runtimeLogPath : currentPath) || downloads) { xSemaphoreGive(disk); return error(r, "409 Conflict", "active_file"); }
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
  String destination = String("http://") + (WiFi.status() == WL_CONNECTED ? WiFi.localIP().toString() : String("192.168.4.1")) + "/";
  httpd_resp_set_status(r, "302 Found"); httpd_resp_set_hdr(r, "Location", destination.c_str());
  return httpd_resp_send(r, nullptr, 0);
}
esp_err_t wifiStatusHandler(httpd_req_t* r) {
  return json(r, String("{\"wifi\":") + WifiControl::status() + ",\"networks\":" + WifiControl::networks() + "}");
}
bool wifiIntent(httpd_req_t* r) {
  char intent[16];
  if (httpd_req_get_hdr_value_str(r, "X-Accelerometer", intent, sizeof(intent)) != ESP_OK || strcmp(intent, "1")) {
    error(r, "403 Forbidden", "invalid_request"); return false;
  }
  if (hostPresent()) { error(r, "409 Conflict", "usb_active"); return false; }
  return true;
}
esp_err_t wifiScanHandler(httpd_req_t* r) {
  if (!wifiIntent(r)) return ESP_OK;
  const char* failure = WifiControl::scan();
  return failure ? error(r, "409 Conflict", failure) : json(r, "{\"ok\":true}");
}
int hexDigit(char c) {
  if (c >= '0' && c <= '9') return c - '0';
  if (c >= 'a' && c <= 'f') return c - 'a' + 10;
  if (c >= 'A' && c <= 'F') return c - 'A' + 10;
  return -1;
}
bool formValue(const String& body, const char* name, String& value) {
  String prefix = String(name) + '=';
  int start = body.startsWith(prefix) ? 0 : body.indexOf('&' + prefix);
  if (start < 0) return false;
  if (start) ++start;
  start += prefix.length();
  value = "";
  for (size_t i = size_t(start); i < body.length() && body[i] != '&'; ++i) {
    char c = body[i];
    if (c == '+') c = ' ';
    else if (c == '%') {
      if (i + 2 >= body.length()) return false;
      int high = hexDigit(body[i + 1]), low = hexDigit(body[i + 2]);
      if (high < 0 || low < 0) return false;
      c = char(high * 16 + low); i += 2;
    }
    if (!c) return false;
    value += c;
  }
  return true;
}
esp_err_t wifiConfigureHandler(httpd_req_t* r) {
  if (!wifiIntent(r)) return ESP_OK;
  if (!r->content_len || r->content_len > 512) return error(r, "400 Bad Request", "invalid_request");
  char buffer[513] = {};
  size_t received = 0;
  while (received < r->content_len) {
    int count = httpd_req_recv(r, buffer + received, r->content_len - received);
    if (count <= 0) { mbedtls_platform_zeroize(buffer, sizeof(buffer)); return error(r, "408 Request Timeout", "invalid_request"); }
    received += size_t(count);
  }
  String body(buffer), mode, ssid, password;
  mbedtls_platform_zeroize(buffer, sizeof(buffer));
  bool valid = body.length() == received && formValue(body, "mode", mode) &&
    formValue(body, "ssid", ssid) && formValue(body, "password", password) && (mode == "ap" || mode == "client");
  const char* failure = valid ? WifiControl::configure(mode == "client", ssid, password) : "invalid_request";
  if (password.length()) mbedtls_platform_zeroize(password.begin(), password.length());
  if (body.length()) mbedtls_platform_zeroize(body.begin(), body.length());
  return failure ? error(r, "400 Bad Request", failure) : json(r, "{\"ok\":true}");
}
void route(const char* path, httpd_method_t method, esp_err_t (*fn)(httpd_req_t*)) {
  httpd_uri_t uri = {}; uri.uri = path; uri.method = method; uri.handler = fn; httpd_register_uri_handler(http, &uri);
}
bool startNetwork() {
  if (!WifiControl::start()) return false;
  httpd_config_t config = HTTPD_DEFAULT_CONFIG();
  config.core_id = 0; config.stack_size = 8192; config.max_open_sockets = 7; config.max_uri_handlers = 14;
  config.lru_purge_enable = true; config.send_wait_timeout = 2; config.recv_wait_timeout = 2;
  config.uri_match_fn = httpd_uri_match_wildcard;
  if (httpd_start(&http, &config) != ESP_OK) { http = nullptr; return false; }
  route("/", HTTP_GET, pageHandler); route("/status", HTTP_GET, pageHandler); route("/api/status", HTTP_GET, statusHandler);
  route("/files", HTTP_GET, pageHandler);
  route("/api/live", HTTP_GET, liveHandler); route("/api/files", HTTP_GET, filesHandler); route("/api/settings", HTTP_GET, settingsHandler);
  route("/api/download", HTTP_GET, downloadHandler); route("/api/command", HTTP_POST, commandHandler);
  route("/api/download", HTTP_POST, archiveHandler);
  // Includes hotspot-detect, generate_204, connecttest/
  // ncsi and arbitrary DNS hostnames. Redirect to the current device address.
  route("/api/wifi", HTTP_GET, wifiStatusHandler);
  route("/api/wifi", HTTP_POST, wifiConfigureHandler);
  route("/api/wifi/scan", HTTP_POST, wifiScanHandler);
  route("/*", HTTP_GET, portalHandler); return true;
}
void network(void*) {
  // Give the USB application time to claim the device before enabling the
  // radio. In particular, reconnecting after reset must not start Wi-Fi while
  // the host is already performing its handshake.
  WifiControl::begin();
  const uint64_t bootGraceUntil = esp_timer_get_time() + 2500000;
  for (;;) {
    if (hostPresent()) {
      if (serving.exchange(false)) {
        // Asynchronous transfers exit within the bounded socket-send timeout.
        while (downloads) vTaskDelay(pdMS_TO_TICKS(10));
        if (http) { httpd_stop(http); http = nullptr; }
        WifiControl::stop();
      }
    } else if (!serving && uint64_t(esp_timer_get_time()) >= bootGraceUntil) {
      serving = startNetwork();
      if (!serving) { WifiControl::stop(); vTaskDelay(pdMS_TO_TICKS(1000)); }
    }
    WifiControl::tick();
    if (WifiControl::resetRequested()) {
      startRequested = false;
      accepting = false;
      stopRequested = true;
      if (xSemaphoreTake(disk, 0) == pdTRUE) {
        bool ready = !recording && !accepting && !startRequested;
        if (ready) { flushRuntimeLog(); ESP.restart(); }
        xSemaphoreGive(disk);
      }
    }
    vTaskDelay(pdMS_TO_TICKS(2));
  }
}
}
void begin(uint32_t boot) {
  bootId = boot; disk = xSemaphoreCreateMutex();
  auto* liveStorage = static_cast<WebLive::Entry*>(heap_caps_calloc(WebLive::Capacity, sizeof(WebLive::Entry), MALLOC_CAP_SPIRAM | MALLOC_CAP_8BIT));
  if (liveStorage) liveHistory.configure(liveStorage, WebLive::Capacity);
  // Keep the large recording/log queues out of internal RAM. Wi-Fi and the
  // HTTP task need internal memory even when PSRAM still has ample free space.
  queue = xQueueCreateWithCaps(QueueSize, sizeof(Sample), MALLOC_CAP_SPIRAM | MALLOC_CAP_8BIT);
  runtimeLogQueue = xQueueCreateWithCaps(256, sizeof(RuntimeLogEntry), MALLOC_CAP_SPIRAM | MALLOC_CAP_8BIT);
  if (!disk || !queue || !runtimeLogQueue) return; // Sensor/USB acquisition remains available.
  if (!SystemUsage::begin()) runtimeLogRecord("event=system_usage_start_failed\n");
  runtimeLogRecord("event=boot boot_id=%08lx monotonic_us=%llu free_heap=%u\n",
    (unsigned long)bootId, (unsigned long long)esp_timer_get_time(), (unsigned)ESP.getFreeHeap());
  if (xTaskCreatePinnedToCore(writer, "SD-writer", 8192, nullptr, 1, nullptr, 0) != pdPASS) return;
  xTaskCreatePinnedToCore(network, "WiFi", 6144, nullptr, 1, nullptr, 0);
}
uint16_t filterCutoffHz() { return activeFilterCutoffHz.load(); }
uint16_t recordIntervalSamples() { return activeRecordIntervalSamples.load(); }
void sensors(uint8_t value) {
  portENTER_CRITICAL(&mux);
  sensorMask = value;
  portEXIT_CRITICAL(&mux);
  runtimeLogRecord("event=sensors mask=%02x\n", value);
}
bool requestSensorDetection() {
  bool expected = false;
  if (!sensorDetectionActive.compare_exchange_strong(expected, true)) return false;
  sensorDetectionRequested = true;
  runtimeLogRecord("event=sensor_detection_start\n");
  return true;
}
bool takeSensorDetectionRequest() { return sensorDetectionRequested.exchange(false); }
bool sensorDetectionInProgress() { return sensorDetectionActive.load(); }
void completeSensorDetection(uint8_t value) {
  sensors(value);
  runtimeLogRecord("event=sensor_detection_complete mask=%02x\n", value);
  sensorDetectionActive = false;
}
void sample(uint8_t sensor, uint64_t us, const int16_t raw[3], const float xyz[3], const float dynamic[3], const float angles[3], uint8_t flags, uint64_t sensorSampleIndex) {
  Sample s = {}; s.sensor = sensor; s.us = us; s.flags = flags; s.sensorSampleIndex = sensorSampleIndex;
  memcpy(s.raw, raw, sizeof(s.raw));
  memcpy(s.xyz, xyz, sizeof(s.xyz));
  memcpy(s.dynamic, dynamic, sizeof(s.dynamic));
  memcpy(s.angles, angles, sizeof(s.angles));
  portENTER_CRITICAL(&mux);
  s.sequence = liveHistory.push(sensor, us, dynamic, angles, flags);
  portEXIT_CRITICAL(&mux);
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
  runtimeLogRecord("event=usb_activity lease_seconds=%lu\n", (unsigned long)leaseSeconds);
  startRequested = false; accepting = false; stopRequested = true;
}
void hostDisconnected() {
  portENTER_CRITICAL(&mux); hostUntil = 0; portEXIT_CRITICAL(&mux);
  runtimeLogRecord("event=usb_disconnected\n");
}
void setUtc(int64_t utcUs) {
  timeval tv = {}; tv.tv_sec = utcUs / 1000000; tv.tv_usec = utcUs % 1000000;
  if (settimeofday(&tv, nullptr) == 0) {
    portENTER_CRITICAL(&mux); synchronized = true; portEXIT_CRITICAL(&mux);
    runtimeLogRecord("event=clock_sync unix_us=%lld\n", (long long)utcUs);
  }
}
}
