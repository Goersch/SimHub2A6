#pragma once
#include <math.h>
#include <stdint.h>
#include "Inclination.h"

namespace SampleFilter {
constexpr unsigned StartupSamples = 800; // One second at 800 Hz; keep sensors stationary.
constexpr unsigned DefaultCutoffHz = 1;
constexpr unsigned MaxCutoffHz = 399;

class GravityEstimator {
  double sum[3] = {};
  unsigned count = 0;
  uint64_t previousUs = 0;
  float gravity[3] = {};
public:
  void reset() {
    count = 0; previousUs = 0;
    for (unsigned axis = 0; axis < 3; ++axis) { sum[axis] = 0; gravity[axis] = 0; }
  }
  // False during initial averaging. Raw inputs are never modified.
  bool update(const float raw[3], uint64_t timestampUs, unsigned cutoffHz, float dynamic[3], float angles[3]) {
    if (count < StartupSamples) {
      for (unsigned axis = 0; axis < 3; ++axis) sum[axis] += raw[axis];
      ++count; previousUs = timestampUs;
      if (count < StartupSamples) return false;
      for (unsigned axis = 0; axis < 3; ++axis) gravity[axis] = float(sum[axis] / StartupSamples);
    } else {
      // Exact exponential discretization of a first-order RC low-pass.
      // FIFO-reconstructed times remain estimates, flagged by acquisition.
      const float dt = timestampUs > previousUs ? float(timestampUs - previousUs) * 1.0e-6f : 0;
      if (timestampUs > previousUs) previousUs = timestampUs;
      if (cutoffHz < 1 || cutoffHz > MaxCutoffHz) cutoffHz = DefaultCutoffHz;
      const float alpha = -expm1f(-6.283185307179586f * cutoffHz * dt);
      for (unsigned axis = 0; axis < 3; ++axis)
        gravity[axis] += alpha * (raw[axis] - gravity[axis]);
    }
    Inclination::fromAcceleration(gravity, angles);
    for (unsigned axis = 0; axis < 3; ++axis) dynamic[axis] = raw[axis] - gravity[axis];
    return true;
  }
};
struct SensorFilter {
  GravityEstimator sensors[4];
  void reset() { for (auto& sensor : sensors) sensor.reset(); }
};
}
