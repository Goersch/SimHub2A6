#pragma once
#include <stdint.h>
#include <stddef.h>
#include <stdio.h>
#include <string.h>
#include <time.h>
#include "Zeroing.h"

namespace LoggerFormat {
constexpr uint64_t SplitBytes = 2ULL * 1024 * 1024 * 1024;
struct Sample {
  uint64_t us;
  uint32_t sequence;
  int16_t raw[3];
  float filtered[3];
  float angles[3];
  uint8_t sensor, flags;
};
struct Assembler {
  Sample pending[4][64] = {};
  unsigned heads[4] = {}, counts[4] = {};
  uint8_t activeMask = 15;
  uint32_t clear() {
    uint32_t discarded = 0;
    for (unsigned i = 0; i < 4; ++i) { discarded += counts[i]; counts[i] = heads[i] = 0; }
    return discarded;
  }
  void configure(uint8_t mask) { clear(); activeMask = mask & 15; }
  unsigned sensorCount() const {
    unsigned count = 0;
    for (unsigned i = 0; i < 4; ++i) if (activeMask & (1 << i)) ++count;
    return count;
  }
  bool push(const Sample& sample, Sample out[4], uint32_t& discarded) {
    unsigned s = sample.sensor;
    if (s >= 4) { ++discarded; return false; }
    if (!(activeMask & (1 << s))) return false;
    if (counts[s] == 64) { heads[s] = (heads[s] + 1) % 64; --counts[s]; ++discarded; }
    pending[s][(heads[s] + counts[s]++) % 64] = sample;
    for (unsigned i = 0; i < 4; ++i) if ((activeMask & (1 << i)) && !counts[i]) return false;
    for (unsigned i = 0; i < 4; ++i) {
      out[i] = {};
      if (!(activeMask & (1 << i))) continue;
      out[i] = pending[i][heads[i]]; heads[i] = (heads[i] + 1) % 64; --counts[i];
    }
    return true;
  }
};
inline bool needsSplit(uint64_t written, size_t buffered, size_t next) {
  return written + buffered + next >= SplitBytes;
}
// Only firmware-generated, flat CSV names are accepted by file endpoints.
inline bool validName(const char* name) {
  size_t n = strlen(name);
  if (n < 5 || n > 95 || strcmp(name + n - 4, ".csv")) return false;
  for (size_t i = 0; i < n - 4; ++i)
    if (!((name[i] >= '0' && name[i] <= '9') || (name[i] >= 'a' && name[i] <= 'z') || name[i] == '-' || name[i] == '_')) return false;
  return true;
}
inline bool validLogName(const char* name) {
  size_t n = strlen(name);
  if (n < 5 || n > 95 || strcmp(name + n - 4, ".log")) return false;
  for (size_t i = 0; i < n - 4; ++i)
    if (!((name[i] >= '0' && name[i] <= '9') || (name[i] >= 'a' && name[i] <= 'z') || name[i] == '-' || name[i] == '_')) return false;
  return true;
}
inline bool validArchiveName(const char* name) {
  if (strlen(name) != 14 || strcmp(name + 10, ".tar")) return false;
  for (unsigned i = 0; i < 10; ++i) {
    if (i == 4 || i == 7) { if (name[i] != '-') return false; }
    else if (name[i] < '0' || name[i] > '9') return false;
  }
  return true;
}
inline bool validRecordingName(const char* name) { return validName(name) || validArchiveName(name); }
inline size_t row(char* out, size_t capacity, const Sample samples[4], uint64_t origin, uint32_t lost, uint32_t overruns, uint8_t activeMask = 15, const Zeroing::Snapshot* zero = nullptr, int64_t startUnixUs = 0) {
  activeMask &= 15;
  if (!activeMask) return 0;
  unsigned first = 0; while (!(activeMask & (1 << first))) ++first;
  char date[40] = {}, clock[16] = {};
  if (startUnixUs > 0) {
    int64_t timestampUs = startUnixUs + int64_t(samples[first].us - origin);
    time_t seconds = time_t(timestampUs / 1000000);
    tm utc = {};
    if (gmtime_r(&seconds, &utc)) {
      snprintf(date, sizeof(date), "%02d.%02d.%04d", utc.tm_mday, utc.tm_mon + 1, utc.tm_year + 1900);
      snprintf(clock, sizeof(clock), "%02d:%02d:%02d:%03u", utc.tm_hour, utc.tm_min, utc.tm_sec,
        unsigned((timestampUs % 1000000) / 1000));
    }
  }
  int used = snprintf(out, capacity, "%s,%s,%llu", date, clock, (unsigned long long)(samples[first].us - origin));
  for (int s = 0; s < 4 && used >= 0 && size_t(used) < capacity; ++s) {
    int n = activeMask & (1 << s)
      ? snprintf(out + used, capacity - used, ",%d,%d,%d", samples[s].raw[0], samples[s].raw[1], samples[s].raw[2])
      : snprintf(out + used, capacity - used, ",,,");
    if (n < 0) return 0;
    used += n;
  }
  for (int s = 0; s < 4 && used >= 0 && size_t(used) < capacity; ++s) {
    int n = activeMask & (1 << s)
      ? snprintf(out + used, capacity - used, ",%.9f,%.9f,%.9f",
          double(samples[s].filtered[0]), double(samples[s].filtered[1]), double(samples[s].filtered[2]))
      : snprintf(out + used, capacity - used, ",,,");
    if (n < 0) return 0;
    used += n;
  }
  for (int s = 0; s < 4 && used >= 0 && size_t(used) < capacity; ++s) {
    int n = activeMask & (1 << s)
      ? snprintf(out + used, capacity - used, ",%llu,%u", (unsigned long long)(samples[s].us - origin), samples[s].flags)
      : snprintf(out + used, capacity - used, ",,");
    if (n < 0) return 0;
    used += n;
  }
  if (used < 0 || size_t(used) >= capacity) return 0;
  int n = snprintf(out + used, capacity - used, ",%lu,%lu", (unsigned long)lost, (unsigned long)overruns);
  if (n < 0) return 0;
  used += n;
  for (int s = 0; s < 4 && used >= 0 && size_t(used) < capacity; ++s) {
    n = zero && (activeMask & zero->readyMask & (1 << s))
      ? snprintf(out + used, capacity - used, ",%.9f,%.9f,%.9f",
          (samples[s].raw[0] - zero->offsets[s][0]) * Zeroing::Scale,
          (samples[s].raw[1] - zero->offsets[s][1]) * Zeroing::Scale,
          (samples[s].raw[2] - zero->offsets[s][2]) * Zeroing::Scale)
      : snprintf(out + used, capacity - used, ",,,");
    if (n < 0) return 0;
    used += n;
  }
  for (int s = 0; s < 4 && used >= 0 && size_t(used) < capacity; ++s) {
    n = zero && (activeMask & zero->readyMask & (1 << s))
      ? snprintf(out + used, capacity - used, ",%.9f,%.9f,%.9f",
          double(samples[s].filtered[0]) - zero->offsets[s][0] * Zeroing::Scale,
          double(samples[s].filtered[1]) - zero->offsets[s][1] * Zeroing::Scale,
          double(samples[s].filtered[2]) - zero->offsets[s][2] * Zeroing::Scale)
      : snprintf(out + used, capacity - used, ",,,");
    if (n < 0) return 0;
    used += n;
  }
  for (int s = 0; s < 4 && used >= 0 && size_t(used) < capacity; ++s) {
    n = activeMask & (1 << s)
      ? snprintf(out + used, capacity - used, ",%.9f,%.9f,%.9f",
          double(samples[s].angles[0]), double(samples[s].angles[1]), double(samples[s].angles[2]))
      : snprintf(out + used, capacity - used, ",,,");
    if (n < 0) return 0;
    used += n;
  }
  if (used < 0 || size_t(used) + 1 >= capacity) return 0;
  out[used++] = '\n'; out[used] = 0;
  return size_t(used);
}
}
