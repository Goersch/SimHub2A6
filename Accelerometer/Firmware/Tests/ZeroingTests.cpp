#include "../Accelerometer/Zeroing.h"
#include "../Accelerometer/LoggerFormat.h"
#include <assert.h>
#include <limits.h>
#include <stdio.h>
#include <vector>

int main() {
  Zeroing::Calibration calibration;
  const uint64_t origin = (1ULL << 48) + 12345;
  for (unsigned sensor = 0; sensor < 4; ++sensor) {
    uint64_t start = origin + sensor * 10000000ULL;
    for (unsigned i = 0; i < 400; ++i) {
      int16_t raw[3] = {int16_t(i % 2 ? 11 : 10), INT16_MIN, INT16_MAX};
      calibration.add(sensor, start + i * 5000, raw);
    }
    assert(!calibration.sensors[sensor].ready);
    int16_t boundary[3] = {1000, 1000, 1000};
    calibration.add(sensor, start + Zeroing::WindowUs, boundary);
    assert(calibration.sensors[sensor].ready && calibration.sensors[sensor].count == 400);
    assert(calibration.sensors[sensor].means[0] == 10.5);
    assert(calibration.sensors[sensor].means[1] == INT16_MIN);
    assert(calibration.sensors[sensor].means[2] == INT16_MAX);
    calibration.add(sensor, start + 9000000, boundary);
    assert(calibration.sensors[sensor].means[0] == 10.5);
    assert(calibration.snapshot().readyMask == (1 << (sensor + 1)) - 1);
  }
  // Timestamp zero is valid, sampling gaps use elapsed time rather than count.
  Zeroing::Window sparse;
  int16_t raw[3] = {7, -9, 25}; sparse.add(0, raw); sparse.add(1999999, raw);
  assert(!sparse.ready); sparse.add(2000000, raw);
  assert(sparse.ready && sparse.count == 2 && sparse.means[1] == -9);
  Zeroing::Window reversed; reversed.add(100, raw); reversed.add(99, raw);
  assert(reversed.count == 1);
  Zeroing::Session session;
  assert(!session.requestDisplay(0, 100) && !session.generation);
  assert(session.requestDisplay(8, 100) && session.generation == 1);
  session.add(3, 99, raw); assert(!session.calibration.sensors[3].started);
  session.add(3, 100, raw);
  assert(!session.requestDisplay(8, 1000000)); // Another client cannot restart the window.
  assert(session.calibration.sensors[3].count == 1);
  session.add(3, 2000099, raw); assert(!session.ready(session.calibration.snapshot()));
  session.add(3, 2000100, raw);
  auto candidate = session.calibration.snapshot();
  assert(session.ready(candidate) && !session.published.readyMask);
  session.publish(candidate);
  assert(!session.collecting && session.published.readyMask == 8);
  session.ensureDisplay(8, 3000000); // Reuse a valid automatic display baseline.
  assert(session.generation == 1 && session.published.offsets[3][0] == 7);
  session.startRecording(8, 4000000); // A recording always establishes a new baseline.
  assert(session.collecting && session.generation == 2 && !session.published.readyMask);
  assert(!session.calibration.sensors[3].count);
  session.stop();
  assert(session.requestDisplay(8, 5000000) && session.generation == 3);
  // Every boot establishes a baseline without a browser command or recording.
  for (uint8_t mask = 1; mask < 16; ++mask) {
    Zeroing::Session boot;
    boot.ensureDisplay(mask, 0);
    assert(boot.collecting && !boot.published.readyMask && boot.generation == 1);
    for (unsigned tick = 0; tick <= 400; ++tick) {
      boot.ensureDisplay(mask, tick * 5000); // Repeated detection must not restart it.
      for (unsigned sensor = 0; sensor < 4; ++sensor) if (mask & (1 << sensor))
        boot.add(sensor, tick * 5000, raw);
    }
    auto zero = boot.calibration.snapshot();
    assert(boot.ready(zero)); boot.publish(zero);
    boot.ensureDisplay(mask, 3000000);
    assert(!boot.collecting && boot.generation == 1 && boot.published.readyMask == mask);
    assert(boot.requestDisplay(mask, 4000000)); // The manual button can replace it.
    boot.ensureDisplay(0, 4000001);
    assert(!boot.collecting && !boot.published.readyMask);
    boot.ensureDisplay(mask, 5000000);
    assert(boot.collecting && boot.generation == 3);
  }
  // Repeated recordings start fresh, and all nonempty port combinations can
  // retain the initial two seconds before applying their final fixed means.
  for (uint8_t mask = 1; mask < 16; ++mask) {
    calibration = {};
    assert(!calibration.snapshot().readyMask);
    std::vector<LoggerFormat::Sample> queued;
    for (unsigned tick = 0; tick <= 400; ++tick) {
      for (unsigned sensor = 0; sensor < 4; ++sensor) if (mask & (1 << sensor)) {
        LoggerFormat::Sample sample = {};
        sample.sensor = uint8_t(sensor); sample.us = origin + tick * 5000;
        sample.raw[0] = int16_t(100 * sensor + (tick % 2));
        sample.raw[1] = -9; sample.raw[2] = 256;
        calibration.add(sensor, sample.us, sample.raw); queued.push_back(sample);
      }
      if (tick < 400) assert(!calibration.snapshot().readyMask);
    }
    assert(queued.size() < 2048);
    const auto zero = calibration.snapshot();
    assert(zero.readyMask == mask);
    LoggerFormat::Assembler assembler; assembler.configure(mask);
    LoggerFormat::Sample frame[4]; uint32_t discarded = 0; unsigned rows = 0;
    for (const auto& sample : queued) if (assembler.push(sample, frame, discarded)) {
      char csv[1536];
      assert(LoggerFormat::row(csv, sizeof(csv), frame, origin, 0, 0, mask, &zero));
      for (unsigned sensor = 0; sensor < 4; ++sensor) if (mask & (1 << sensor)) {
        assert(frame[sensor].raw[0] == int16_t(100 * sensor + rows % 2));
        assert(zero.offsets[sensor][0] == 100 * sensor + 0.5);
      }
      ++rows;
    }
    assert(rows == 401 && !discarded && !assembler.clear());
  }
  puts("Zeroing tests passed");
}
