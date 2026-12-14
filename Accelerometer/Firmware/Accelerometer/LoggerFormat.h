#pragma once
#include <stdint.h>
#include <stddef.h>
#include <stdio.h>
#include <string.h>

namespace LoggerFormat {
constexpr uint64_t SplitBytes = 2ULL * 1024 * 1024 * 1024;
struct Sample {
  uint64_t us;
  uint32_t sequence;
  int16_t raw[3];
  uint8_t sensor, flags;
};
struct Assembler {
  Sample pending[4][64] = {};
  unsigned heads[4] = {}, counts[4] = {};
  uint32_t clear() {
    uint32_t discarded = 0;
    for (unsigned i = 0; i < 4; ++i) { discarded += counts[i]; counts[i] = heads[i] = 0; }
    return discarded;
  }
  bool push(const Sample& sample, Sample out[4], uint32_t& discarded) {
    unsigned s = sample.sensor;
    if (s >= 4) { ++discarded; return false; }
    if (counts[s] == 64) { heads[s] = (heads[s] + 1) % 64; --counts[s]; ++discarded; }
    pending[s][(heads[s] + counts[s]++) % 64] = sample;
    for (unsigned i = 0; i < 4; ++i) if (!counts[i]) return false;
    for (unsigned i = 0; i < 4; ++i) { out[i] = pending[i][heads[i]]; heads[i] = (heads[i] + 1) % 64; --counts[i]; }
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
inline size_t row(char* out, size_t capacity, const Sample samples[4], uint64_t origin, uint32_t lost, uint32_t overruns) {
  int used = snprintf(out, capacity, "%llu", (unsigned long long)(samples[0].us - origin));
  for (int s = 0; s < 4 && used >= 0 && size_t(used) < capacity; ++s) {
    int n = snprintf(out + used, capacity - used, ",%d,%d,%d", samples[s].raw[0], samples[s].raw[1], samples[s].raw[2]);
    if (n < 0) return 0;
    used += n;
  }
  for (int s = 0; s < 4 && used >= 0 && size_t(used) < capacity; ++s) {
    int n = snprintf(out + used, capacity - used, ",%llu,%u", (unsigned long long)(samples[s].us - origin), samples[s].flags);
    if (n < 0) return 0;
    used += n;
  }
  if (used < 0 || size_t(used) >= capacity) return 0;
  int n = snprintf(out + used, capacity - used, ",%lu,%lu\n", (unsigned long)lost, (unsigned long)overruns);
  return n > 0 && size_t(used + n) < capacity ? size_t(used + n) : 0;
}
}
