#pragma once
#include <stdint.h>

namespace Autonomous {
void begin(uint32_t boot);
// Acquisition calls these without waiting for SD or network activity.
void sample(uint8_t sensor, uint64_t us, const int16_t raw[3], const float filtered[3], const float angles[3], uint8_t flags, uint64_t sensorSampleIndex);
void sensors(uint8_t mask);
bool requestSensorDetection();
bool takeSensorDetectionRequest();
bool sensorDetectionInProgress();
void completeSensorDetection(uint8_t mask);
uint16_t filterCutoffHz();
void hostActivity(uint32_t leaseSeconds = 10);
void hostDisconnected();
void setUtc(int64_t utcUs);
}
