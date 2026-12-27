#include "../Accelerometer/ResourceStats.h"
#include <assert.h>
#include <math.h>
#include <stdio.h>

int main() {
  using namespace ResourceStats;
  CpuMeter cpu;
  uint32_t idle[2] = {100, 200};
  assert(!cpu.update(1000000, idle)); // Baseline, not a fictional first percentage.
  idle[0] += 750000; idle[1] += 250000;
  assert(cpu.update(2000000, idle));
  assert(fabs(cpu.percent[0] - 25) < .001 && fabs(cpu.percent[1] - 75) < .001);
  idle[0] += 2000000; // A delayed sample uses its actual two-second interval.
  assert(cpu.update(4000000, idle));
  assert(cpu.percent[0] == 0 && cpu.percent[1] == 100);
  assert(!cpu.update(4000000, idle));
  assert(!cpu.update(3999999, idle));
  CpuMeter wrapped;
  idle[0] = 0xfffffff0U; idle[1] = 0xfffffff0U;
  assert(!wrapped.update(1000000, idle));
  idle[0] += 500000; idle[1] += 1000000;
  assert(wrapped.update(2000000, idle));
  assert(fabs(wrapped.percent[0] - 50) < .001 && wrapped.percent[1] == 0);
  idle[1] += 1000001; // Tiny cross-core sampling skew must not produce negatives.
  assert(wrapped.update(3000000, idle));
  assert(wrapped.percent[0] == 100 && wrapped.percent[1] == 0);
  assert(!wrapped.update(3000000ULL + UINT32_MAX + 1ULL, idle));
  idle[0] += 1000000;
  assert(wrapped.update(4000000ULL + UINT32_MAX + 1ULL, idle));
  assert(wrapped.percent[0] == 0 && wrapped.percent[1] == 100);
  assert(usedPercent(1000, 1000) == 0);
  assert(usedPercent(1000, 0) == 100);
  assert(fabs(usedPercent(1000, 250) - 75) < .001);
  assert(usedPercent(0, 0) < 0); // Missing PSRAM is unavailable, not zero percent used.
  assert(usedPercent(1000, 1001) == 0);
  assert(fabs(usedPercent(8 * 1024 * 1024, 6 * 1024 * 1024) - 25) < .001);
  puts("PASS: per-core interval CPU load, idle-counter wrap, delayed sampling, unavailable baselines and RAM percentages");
}
