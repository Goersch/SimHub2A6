#pragma once
#include <math.h>

namespace SampleFilter {
class Biquad {
  bool initialized = false;
  float x1 = 0, x2 = 0, y1 = 0, y2 = 0;
  float b0 = 1, b1 = 0, b2 = 0, a1 = 0, a2 = 0;
public:
  void configure(unsigned cutoffHz, unsigned sampleRateHz) {
    reset();
    if (!cutoffHz || cutoffHz * 2 >= sampleRateHz) {
      b0 = 1; b1 = b2 = a1 = a2 = 0;
      return;
    }
    constexpr float Pi = 3.14159265358979323846f;
    constexpr float InverseSqrtTwo = 0.70710678118654752440f;
    float omega = 2 * Pi * cutoffHz / sampleRateHz;
    float cosine = cosf(omega), alpha = sinf(omega) * InverseSqrtTwo;
    float a0 = 1 + alpha;
    b0 = (1 - cosine) * 0.5f / a0;
    b1 = (1 - cosine) / a0;
    b2 = b0;
    a1 = -2 * cosine / a0;
    a2 = (1 - alpha) / a0;
  }
  float update(float x) {
    if (!initialized) {
      initialized = true; x1 = x2 = x; y1 = y2 = x;
      return x;
    }
    // 2nd-order Butterworth low-pass:
    // y[n] = b0*x[n] + b1*x[n-1] + b2*x[n-2] - a1*y[n-1] - a2*y[n-2]
    float y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
    x2 = x1; x1 = x; y2 = y1; y1 = y;
    return y;
  }
  void reset() { initialized = false; x1 = x2 = y1 = y2 = 0; }
};
struct AxisFilter { Biquad axes[3]; };
struct SensorFilter {
  AxisFilter sensors[4];
  void configure(unsigned cutoffHz, unsigned sampleRateHz) {
    for (unsigned sensor = 0; sensor < 4; ++sensor)
      for (unsigned axis = 0; axis < 3; ++axis)
        sensors[sensor].axes[axis].configure(cutoffHz, sampleRateHz);
  }
  void reset() {
    for (unsigned sensor = 0; sensor < 4; ++sensor)
      for (unsigned axis = 0; axis < 3; ++axis) sensors[sensor].axes[axis].reset();
  }
};
}
