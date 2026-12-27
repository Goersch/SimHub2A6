#pragma once
#include <stdint.h>

// ESP32-S3 DevKitC-1 N16R8 / four ADXL346 (ADXL345 compatible). Sensor IDs are protocol values.
constexpr int SCK_PINS[4] = {46, 3, 38, 12}; // -> SCI/SCL/SCLK
// ESP32-S3: GPIO46 supports output; GPIO46 and GPIO3 are strapping pins.
// Keep external loads high impedance during reset (no SCLK pull-up on GPIO46).
constexpr int PIN_MISO = 13;  // -> SDO (all)
constexpr int PIN_MOSI = 11;  // Common 74HC32 input, NOT directly to all SDA pins.
constexpr int CS_PINS[4] = {8, 7, 16, 4};
constexpr int INT_PINS[4] = {10, 9, 21, 47};
// Each 74HC32 gate: output_i = GPIO11 OR CS_PINS[i] -> SDA/SDI_i.
// With active-low CS selected, SDI follows MOSI unchanged; deselected SDI is HIGH.
// Gate outputs stay separate. GPIO11 remains the normal hardware-SPI MOSI pin.
constexpr int SD_SCK = 2;
constexpr int SD_MOSI = 42;
constexpr int SD_MISO = 1;
constexpr int SD_CS = 41;
constexpr int PIN_BOOT = 0; // ESP32-S3 DevKitC-1 BOOT button, active low.
constexpr unsigned SD_HZ = 9000000;
constexpr uint32_t SERIAL_BAUD = 921600;
constexpr uint32_t SPI_HZ = 1000000;
constexpr uint16_t SAMPLE_RATE_HZ = 800;
constexpr uint8_t ADXL_BW_RATE = 0x0D;  // 800 Hz, normal power, nominal 400 Hz bandwidth
constexpr uint16_t BLOCK_SAMPLES = 32;
constexpr uint32_t MAX_BLOCK_AGE_US = 50000;
constexpr uint32_t CONFIGURATION_ID = 0xAD340005;
constexpr float ACCELERATION_SCALE = 0.0039f * 9.80665f;  // full resolution: 3.9 mg/LSB
static_assert(BLOCK_SAMPLES <= 32, "Protocol limit");
