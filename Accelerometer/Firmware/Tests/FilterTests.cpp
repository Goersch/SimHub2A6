#include "Filter.h"
#include <cassert>
#include <cmath>
#include <cstdio>
#include <cstring>

namespace {
using SampleFilter::GravityEstimator;
constexpr float G = 9.80665f;
uint64_t prime(GravityEstimator& filter, const float input[3], float dynamic[3], float angles[3]) {
  uint64_t now = 1000000;
  for (unsigned i = 0; i < SampleFilter::StartupSamples; ++i, now += 1250)
    assert(filter.update(input, now, 1, dynamic, angles) == (i + 1 == SampleFilter::StartupSamples));
  return now - 1250;
}
void near(float actual, double expected, double tolerance = 0.0001) {
  if (std::fabs(actual - expected) > tolerance) {
    std::fprintf(stderr, "actual %.9f expected %.9f\n", double(actual), expected);
    assert(false);
  }
}
}
int main() {
  float dynamic[3] = {}, angles[3] = {};
  const float directions[][3] = {{0,0,1},{0,0,-1},{1,0,0},{-1,0,0},{0,1,0},{0,-1,0},{0.6f,0,0.8f},{-0.48f,0.64f,-0.6f}};
  for (const auto& direction : directions) {
    GravityEstimator filter;
    float input[3];
    for (unsigned axis = 0; axis < 3; ++axis) input[axis] = direction[axis] * G;
    float original[3]; std::memcpy(original, input, sizeof(input));
    uint64_t now = prime(filter, input, dynamic, angles);
    for (unsigned axis = 0; axis < 3; ++axis) near(dynamic[axis], 0);
    for (unsigned sample = 0; sample < 2000; ++sample) filter.update(input, now += 1250, 1, dynamic, angles);
    for (unsigned axis = 0; axis < 3; ++axis) near(dynamic[axis], 0);
    assert(std::memcmp(input, original, sizeof(input)) == 0);
    float expectedAngles[3]; Inclination::fromAcceleration(input, expectedAngles);
    for (unsigned axis = 0; axis < 3; ++axis) near(angles[axis], expectedAngles[axis]);
  }
  // Initialization uses the mean of all 800 stationary samples, not the first value.
  GravityEstimator averaged;
  for (unsigned i = 0; i < SampleFilter::StartupSamples; ++i) {
    float noisy[3] = {i % 2 ? -0.5f : 0.5f, 0, G};
    bool ready = averaged.update(noisy, 1000000 + i * 1250ULL, 1, dynamic, angles);
    assert(ready == (i + 1 == SampleFilter::StartupSamples));
  }
  near(angles[0], 0); near(angles[2], 90); near(dynamic[0], -0.5);

  const float upright[3] = {0,0,G}, moved[3] = {2,0,G};
  GravityEstimator jittered, uniform;
  uint64_t time = prime(jittered, upright, dynamic, angles);
  uint64_t uniformTime = prime(uniform, upright, dynamic, angles);
  const unsigned intervals[] = {1000,1500,800,1700,1250,1250,500,2000};
  unsigned elapsed = 0;
  for (unsigned dt : intervals) {
    elapsed += dt;
    jittered.update(moved, time += dt, 1, dynamic, angles);
    near(dynamic[0], 2 * std::exp(-2 * 3.14159265358979323846 * elapsed / 1000000), 0.00001);
  }
  float other[3], otherAngles[3];
  for (unsigned i = 0; i < 8; ++i) uniform.update(moved, uniformTime += 1250, 1, other, otherAngles);
  near(dynamic[0], other[0], 0.00001); // Identical total elapsed time, different dt.
  assert(angles[0] < 1); // The immediate raw-vector tilt would be over 11 degrees.
  near(dynamic[2], 0);
  const float before = dynamic[0];
  jittered.update(moved, time, 1, dynamic, angles); near(dynamic[0], before);
  jittered.update(moved, time - 1, 1, dynamic, angles); near(dynamic[0], before);
  // A real sampling gap must change the filter by its elapsed time.
  jittered.update(moved, time += 200000, 1, dynamic, angles);
  near(dynamic[0], before * std::exp(-2 * 3.14159265358979323846 * 0.2), 0.00001);
  const float beforeChange = dynamic[0];
  jittered.update(moved, time += 1000, 5, dynamic, angles);
  near(dynamic[0], beforeChange * std::exp(-2 * 3.14159265358979323846 * 5 * 0.001), 0.00001);
  for (unsigned i = 0; i < 4000; ++i) jittered.update(moved, time += 1250, 1, dynamic, angles);
  near(dynamic[0], 0); // Sustained acceleration is eventually indistinguishable from gravity.

  SampleFilter::SensorFilter sensors;
  for (unsigned sensor = 0; sensor < 4; ++sensor) {
    float orientation[3] = {float(sensor), 0, G};
    prime(sensors.sensors[sensor], orientation, dynamic, angles);
    near(dynamic[0], 0);
  }
  for (unsigned sensor = 0; sensor < 4; ++sensor) {
    float orientation[3] = {float(sensor), 0, G};
    sensors.sensors[sensor].update(orientation, 3000000, 1, dynamic, angles);
    near(dynamic[0], 0);
  }
  sensors.reset();
  assert(!sensors.sensors[0].update(upright, 1, 1, dynamic, angles));
  GravityEstimator zero;
  const float noGravity[3] = {};
  prime(zero, noGravity, dynamic, angles);
  for (unsigned axis = 0; axis < 3; ++axis) assert(std::isfinite(angles[axis]) && dynamic[axis] == 0);
  std::puts("PASS: stationary startup averaging, arbitrary orientation, actual dt, independent sensors, raw preservation and dynamic acceleration");
}
