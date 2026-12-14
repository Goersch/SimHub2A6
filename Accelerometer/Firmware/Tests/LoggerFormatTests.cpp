#include "../Accelerometer/LoggerFormat.h"
#include <assert.h>
#include <limits.h>
#include <stdio.h>
#include <string>
#include <vector>

int main() {
  using namespace LoggerFormat;
  assert(validName("2026-12-14_19-30-00_s1_0.csv"));
  assert(validName("unsynced_ab123456_1234_s1_0.csv"));
  for (const char* name : {"../secret.csv", "/secret.csv", "a.csv/", "x.CSV", "a\".csv", "x%2fc.csv", "a\\b.csv", ".csv", "a\n.csv"}) assert(!validName(name));
  Sample samples[4] = {};
  for (int s = 0; s < 4; ++s) {
    samples[s].us = 10000000 + 125 * s; samples[s].sensor = uint8_t(s);
    samples[s].raw[0] = INT16_MIN; samples[s].raw[1] = INT16_MAX; samples[s].raw[2] = int16_t(-s);
    samples[s].flags = uint8_t(s * 2);
  }
  char text[384]; size_t n = row(text, sizeof(text), samples, 9999000, 123, 32);
  assert(n && text[n - 1] == '\n');
  const char* expected = "1000,-32768,32767,0,-32768,32767,-1,-32768,32767,-2,-32768,32767,-3,1000,0,1125,2,1250,4,1375,6,123,32\n";
  assert(std::string(text, n) == expected);
  char tiny[12]; assert(!row(tiny, sizeof(tiny), samples, 9999000, 0, 0));
  // Large monotonic timestamps retain their integer microseconds exactly.
  for (auto& sample : samples) sample.us += 1ULL << 48;
  n = row(text, sizeof(text), samples, (1ULL << 48) + 9999000, 123, 32);
  assert(std::string(text, n) == expected);
  assert(SplitBytes < 0xffffffffULL);
  assert(!needsSplit(SplitBytes - 8192, 4096, 4095));
  assert(needsSplit(SplitBytes - 8192, 4096, 4096));
  Assembler assembler; Sample frame[4], sample = {}; uint32_t discarded = 0;
  // Independent sensors can arrive as FIFO bursts: no duplication, rounding,
  // or replacement by the most recent value is allowed when grouping.
  for (unsigned s = 0; s < 3; ++s) for (unsigned tick = 0; tick < 32; ++tick) {
    sample.sensor = uint8_t(s); sample.us = tick * 5000 + s; sample.raw[0] = int16_t(tick);
    assert(!assembler.push(sample, frame, discarded));
  }
  for (unsigned tick = 0; tick < 32; ++tick) {
    sample.sensor = 3; sample.us = tick * 5000 + 3; sample.raw[0] = int16_t(tick);
    assert(assembler.push(sample, frame, discarded));
    for (unsigned s = 0; s < 4; ++s) { assert(frame[s].us == tick * 5000 + s); assert(frame[s].raw[0] == int16_t(tick)); }
  }
  assert(discarded == 0 && assembler.clear() == 0);
  sample.sensor = 0;
  for (unsigned tick = 0; tick < 70; ++tick) { sample.us = tick; assert(!assembler.push(sample, frame, discarded)); }
  assert(discarded == 6);
  for (unsigned s = 1; s < 4; ++s) { sample.sensor = uint8_t(s); bool complete = assembler.push(sample, frame, discarded); assert(complete == (s == 3)); }
  assert(frame[0].us == 6); // Oldest retained sample, not the newest.
  assert(assembler.clear() == 63);
  puts("Logger format tests passed");
}
