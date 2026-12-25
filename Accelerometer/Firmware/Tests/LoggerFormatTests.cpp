#include "../Accelerometer/LoggerFormat.h"
#include <assert.h>
#include <limits.h>
#include <stdio.h>
#include <string>
#include <vector>
#include <cmath>

int main() {
  using namespace LoggerFormat;
  assert(validName("2026-12-14_19-30-00_s1_0.csv"));
  assert(validName("unsynced_ab123456_1234_s1_0.csv"));
  for (const char* name : {"../secret.csv", "/secret.csv", "a.csv/", "x.CSV", "a\".csv", "x%2fc.csv", "a\\b.csv", ".csv", "a\n.csv"}) assert(!validName(name));
  assert(validLogName("boot_ab123456_1234.log"));
  for (const char* name : {"../secret.log", "/secret.log", "a.log/", "x.LOG", "a.csv", ".log", "a\n.log"}) assert(!validLogName(name));
  Sample samples[4] = {};
  for (int s = 0; s < 4; ++s) {
    samples[s].us = 10000000 + 125 * s; samples[s].sensor = uint8_t(s);
    samples[s].raw[0] = INT16_MIN; samples[s].raw[1] = INT16_MAX; samples[s].raw[2] = int16_t(-s);
    samples[s].flags = uint8_t(s * 2);
  }
  char text[1536]; size_t n = row(text, sizeof(text), samples, 9999000, 123, 32);
  assert(n && text[n - 1] == '\n');
  std::string expected = ",,1000,-32768,32767,0,-32768,32767,-1,-32768,32767,-2,-32768,32767,-3";
  for (unsigned i = 0; i < 4; ++i) expected += ",0.000000000,0.000000000,0.000000000";
  expected += ",1000,0,1125,2,1250,4,1375,6,123,32" + std::string(24, ',');
  for (unsigned i = 0; i < 4; ++i) expected += ",0.000000000,0.000000000,0.000000000";
  expected += "\n";
  assert(std::string(text, n) == expected);
  n = row(text, sizeof(text), samples, 9999000, 123, 32, 15, nullptr, 1767323045123000LL);
  assert(std::string(text, n).find("02.01.2026,03:04:05:124,1000,") == 0);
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
  // Every nonempty port combination records without waiting for absent ports.
  // Missing values keep their columns but remain empty, including timestamps.
  for (uint8_t mask = 1; mask < 16; ++mask) {
    assembler.configure(mask); discarded = 0;
    unsigned active = 0; for (unsigned s = 0; s < 4; ++s) if (mask & (1 << s)) ++active;
    assert(assembler.sensorCount() == active);
    for (unsigned tick = 0; tick < 3; ++tick) {
      unsigned received = 0;
      for (unsigned s = 0; s < 4; ++s) {
        sample = {}; sample.sensor = uint8_t(s); sample.us = 10000000 + tick * 5000;
        sample.raw[0] = int16_t(10 + s); sample.flags = 2;
        if (mask & (1 << s)) ++received;
        bool complete = assembler.push(sample, frame, discarded);
        assert(complete == (bool(mask & (1 << s)) && received == active));
        if (!complete) continue;
        n = row(text, sizeof(text), frame, 9999000, 7, 8, mask);
        std::string expectedRow = ",," + std::to_string(1000 + tick * 5000);
        for (unsigned port = 0; port < 4; ++port)
          expectedRow += mask & (1 << port) ? "," + std::to_string(10 + port) + ",0,0" : ",,,";
        for (unsigned port = 0; port < 4; ++port)
          expectedRow += mask & (1 << port) ? ",0.000000000,0.000000000,0.000000000" : ",,,";
        for (unsigned port = 0; port < 4; ++port)
          expectedRow += mask & (1 << port) ? "," + std::to_string(1000 + tick * 5000) + ",2" : ",,";
        expectedRow += ",7,8" + std::string(24, ',');
        for (unsigned port = 0; port < 4; ++port)
          expectedRow += mask & (1 << port) ? ",0.000000000,0.000000000,0.000000000" : ",,,";
        expectedRow += "\n";
        assert(n && std::string(text, n) == expectedRow);
      }
    }
    assert(discarded == 0 && assembler.clear() == 0);
  }
  assembler.configure(0); sample.sensor = 3;
  assert(!assembler.push(sample, frame, discarded));
  assert(!row(text, sizeof(text), samples, 0, 0, 0, 0));
  // Reconfiguration discards old pending samples before a new recording.
  assembler.configure(5); sample.sensor = 0;
  assert(!assembler.push(sample, frame, discarded));
  assembler.configure(8); sample.sensor = 3;
  assert(assembler.push(sample, frame, discarded));
  assert(assembler.clear() == 0);
  Zeroing::Snapshot zero;
  zero.readyMask = 15;
  for (unsigned s = 0; s < 4; ++s) {
    samples[s] = {}; samples[s].sensor = uint8_t(s); samples[s].us = 10000000 + 125 * s;
    samples[s].raw[0] = 11; samples[s].raw[1] = INT16_MAX; samples[s].raw[2] = INT16_MIN;
    zero.offsets[s][0] = 10.5; zero.offsets[s][1] = INT16_MIN; zero.offsets[s][2] = INT16_MAX;
  }
  n = row(text, sizeof(text), samples, 9999000, 0, 0, 15, &zero);
  assert(n && samples[0].raw[0] == 11);
  auto fields = [](const std::string& line) {
    std::vector<std::string> result;
    size_t start = 0;
    for (size_t i = 0; i < line.size(); ++i) if (line[i] == ',' || line[i] == '\n') { result.push_back(line.substr(start, i - start)); start = i + 1; }
    return result;
  };
  auto values = fields(std::string(text, n));
  assert(values.size() == 73 && values[3] == "11" && values[4] == "32767");
  for (unsigned s = 0; s < 4; ++s) {
    assert(std::abs(std::stod(values[37 + 3 * s]) - 0.5 * Zeroing::Scale) < 1e-9);
    assert(std::abs(std::stod(values[38 + 3 * s]) - 65535 * Zeroing::Scale) < 1e-9);
    assert(std::abs(std::stod(values[39 + 3 * s]) + 65535 * Zeroing::Scale) < 1e-9);
  }
  n = row(text, sizeof(text), samples, 9999000, 0, 0, 8, &zero);
  values = fields(std::string(text, n));
  assert(values.size() == 73 && values[37].empty() && !values[46].empty());
  zero.readyMask = 0;
  n = row(text, sizeof(text), samples, 9999000, 0, 0, 8, &zero);
  values = fields(std::string(text, n));
  for (unsigned i = 37; i < 61; ++i) assert(values[i].empty());
  for (unsigned i = 61; i < 70; ++i) assert(values[i].empty());
  assert(values[70] == "0.000000000" && values[72] == "0.000000000");
  puts("Logger format tests passed");
}
