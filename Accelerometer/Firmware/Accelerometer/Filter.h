#pragma once

namespace SampleFilter {
class Biquad {
  bool initialized = false;
  float x1 = 0, x2 = 0, y1 = 0, y2 = 0;
public:
  float update(float x) {
    if (!initialized) {
      initialized = true; x1 = x2 = x; y1 = y2 = x;
      return x;
    }
    // 2nd-order Butterworth low-pass, 10 Hz cutoff at 200 Hz:
    // y[n] = b0*x[n] + b1*x[n-1] + b2*x[n-2] - a1*y[n-1] - a2*y[n-2]
    constexpr float b0 = 0.020083365f;
    constexpr float b1 = 0.040166729f;
    constexpr float b2 = 0.020083365f;
    constexpr float a1 = -1.561018075f;
    constexpr float a2 = 0.641351538f;
    float y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
    x2 = x1; x1 = x; y2 = y1; y1 = y;
    return y;
  }
  void reset() { initialized = false; x1 = x2 = y1 = y2 = 0; }
};
struct AxisFilter { Biquad axes[3]; };
struct SensorFilter {
  AxisFilter sensors[4];
  void reset() {
    for (unsigned sensor = 0; sensor < 4; ++sensor)
      for (unsigned axis = 0; axis < 3; ++axis) sensors[sensor].axes[axis].reset();
  }
};
}
