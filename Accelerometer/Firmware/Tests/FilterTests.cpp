#include "Filter.h"
#include <cmath>
#include <cstdio>

namespace {
bool check(bool condition, const char* message) {
  if (!condition) std::fprintf(stderr, "%s\n", message);
  return condition;
}

double rms(SampleFilter::Biquad& filter, double frequencyHz) {
  double sum = 0, inputSum = 0;
  for (unsigned i = 0; i < 4000; ++i) {
    float input = static_cast<float>(std::sin(2 * 3.14159265358979323846 * frequencyHz * i / 800));
    float output = filter.update(input);
    if (i >= 2000) { sum += double(output) * output; inputSum += double(input) * input; }
  }
  return std::sqrt(sum / inputSum);
}
}

int main() {
  bool ok = true;
  SampleFilter::Biquad filter;
  filter.configure(10, 800);
  const double lowFrequencyGain = rms(filter, 2);
  filter.configure(10, 800);
  const double highFrequencyGain = rms(filter, 50);
  if (!(lowFrequencyGain > 0.98 && lowFrequencyGain < 1.02))
    std::fprintf(stderr, "2 Hz gain: %.8f\n", lowFrequencyGain);
  if (!(highFrequencyGain < 0.05))
    std::fprintf(stderr, "50 Hz gain at 10 Hz cutoff: %.8f\n", highFrequencyGain);
  ok &= check(lowFrequencyGain > 0.98 && lowFrequencyGain < 1.02,
              "10 Hz cutoff should preserve a 2 Hz signal");
  ok &= check(highFrequencyGain < 0.05,
              "10 Hz cutoff should attenuate a 50 Hz signal");
  filter.configure(50, 800);
  const double configuredGain = rms(filter, 50);
  if (!(configuredGain > 0.70 && configuredGain < 0.72))
    std::fprintf(stderr, "50 Hz gain at 50 Hz cutoff: %.8f\n", configuredGain);
  ok &= check(configuredGain > 0.70 && configuredGain < 0.72,
              "Changing the cutoff should change the filter response");

  const unsigned cutoffs[] = {0, 400, 401, 1000};
  for (unsigned cutoff : cutoffs) {
    filter.configure(cutoff, 800);
    for (unsigned i = 0; i < 10; ++i) {
      float input = float(i) - 5;
      if (!check(filter.update(input) == input, "disabled/Nyquist filter must pass samples unchanged"))
        ok = false;
    }
  }
  return ok ? 0 : 1;
}
