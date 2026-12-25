#pragma once
#include <stdint.h>

namespace Zeroing {
constexpr uint64_t WindowUs = 2000000;
constexpr double Scale = 0.0039 * 9.80665;
struct Snapshot {
  uint8_t readyMask = 0;
  double offsets[4][3] = {};
};
struct Window {
  uint64_t firstUs = 0;
  int64_t sums[3] = {};
  uint32_t count = 0;
  double means[3] = {};
  bool started = false, ready = false;
  void add(uint64_t us, const int16_t raw[3]) {
    if (ready) return;
    if (!started) { firstUs = us; started = true; }
    if (us < firstUs) return;
    // The sample at the boundary belongs to the measured signal, not the mean.
    if (us - firstUs >= WindowUs) {
      for (unsigned axis = 0; axis < 3; ++axis) means[axis] = double(sums[axis]) / count;
      ready = true; return;
    }
    for (unsigned axis = 0; axis < 3; ++axis) sums[axis] += raw[axis];
    ++count;
  }
};
struct Calibration {
  Window sensors[4];
  void add(unsigned sensor, uint64_t us, const int16_t raw[3]) {
    if (sensor < 4) sensors[sensor].add(us, raw);
  }
  Snapshot snapshot() const {
    Snapshot result;
    for (unsigned sensor = 0; sensor < 4; ++sensor) {
      if (!sensors[sensor].ready) continue;
      result.readyMask |= 1 << sensor;
      for (unsigned axis = 0; axis < 3; ++axis) result.offsets[sensor][axis] = sensors[sensor].means[axis];
    }
    return result;
  }
};
struct Session {
  Calibration calibration;
  Snapshot published;
  uint32_t generation = 0;
  uint64_t origin = 0;
  uint8_t targetMask = 0;
  bool collecting = false;
  void ensureDisplay(uint8_t mask, uint64_t us) {
    mask &= 15;
    published.readyMask &= mask;
    if (!mask) { stop(); return; }
    if (collecting && targetMask == mask) return;
    if ((published.readyMask & mask) == mask) return;
    collecting = false;
    requestDisplay(mask, us);
  }
  void startRecording(uint8_t mask, uint64_t us) {
    calibration = {}; published = {}; ++generation;
    origin = us; targetMask = mask & 15; collecting = targetMask != 0;
  }
  bool requestDisplay(uint8_t mask, uint64_t us) {
    mask &= 15;
    if (!mask || collecting) return false;
    calibration = {}; origin = us; targetMask = mask; collecting = true;
    ++generation;
    return true;
  }
  void add(unsigned sensor, uint64_t us, const int16_t raw[3]) {
    if (collecting && us >= origin && sensor < 4 && (targetMask & (1 << sensor))) calibration.add(sensor, us, raw);
  }
  bool ready(const Snapshot& candidate) const {
    return targetMask && (candidate.readyMask & targetMask) == targetMask;
  }
  void publish(const Snapshot& candidate) { published = candidate; collecting = false; }
  void stop() { collecting = false; }
};
}
