#pragma once
#include <stdint.h>
#include <stddef.h>

namespace ResourceStats {
inline float usedPercent(size_t total, size_t free) {
  if (!total) return -1;
  if (free > total) free = total;
  return float(100.0 * double(total - free) / double(total));
}
class CpuMeter {
  bool initialized = false;
  uint64_t previousUs = 0;
  uint32_t previousIdle[2] = {};
public:
  float percent[2] = {};
  bool update(uint64_t nowUs, const uint32_t idleUs[2]) {
    const uint64_t elapsed = nowUs > previousUs ? nowUs - previousUs : 0;
    const bool valid = initialized && elapsed && elapsed <= UINT32_MAX;
    for (unsigned core = 0; core < 2; ++core) {
      // SDK idle counters wrap at 32 bits; subtraction retains the interval.
      uint32_t idle = idleUs[core] - previousIdle[core];
      if (valid) percent[core] = idle >= elapsed ? 0 : float(100.0 * (1.0 - double(idle) / double(elapsed)));
      previousIdle[core] = idleUs[core];
    }
    previousUs = nowUs; initialized = true;
    return valid;
  }
};
struct Snapshot {
  uint64_t sampledUs = 0;
  bool cpuValid = false;
  float cpu[2] = {};
  size_t ramTotal = 0, ramFree = 0, psramTotal = 0, psramFree = 0;
};
}
