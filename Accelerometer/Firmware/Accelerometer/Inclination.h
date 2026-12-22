#pragma once
#include <math.h>

namespace Inclination {
constexpr float RadiansToDegrees = 57.29577951308232f;

inline void fromAcceleration(const float xyz[3], float angles[3]) {
  for (unsigned axis = 0; axis < 3; ++axis) {
    const unsigned first = (axis + 1) % 3;
    const unsigned second = (axis + 2) % 3;
    angles[axis] = atan2f(xyz[axis], sqrtf(xyz[first] * xyz[first] + xyz[second] * xyz[second])) * RadiansToDegrees;
  }
}
}
