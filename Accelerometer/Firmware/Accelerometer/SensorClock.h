#pragma once
#include <Arduino.h>
#include <driver/gpio.h>
#include <esp_rom_gpio.h>
#include <soc/gpio_sig_map.h>
#include "BoardConfig.h"

static_assert(GPIO_IS_VALID_OUTPUT_GPIO(SCK_PINS[0]) &&
              GPIO_IS_VALID_OUTPUT_GPIO(SCK_PINS[1]) &&
              GPIO_IS_VALID_OUTPUT_GPIO(SCK_PINS[2]) &&
              GPIO_IS_VALID_OUTPUT_GPIO(SCK_PINS[3]), "Sensor SCK requires output-capable GPIOs");

// One FSPI controller, four separately wired clocks. HSPI remains available
// for SD; flash/Octal PSRAM retain their dedicated SPI0/1 pins.
class SensorClock {
  int activePin = SCK_PINS[0]; // SPIClass::begin initially attaches this pin.
public:
  void prepare() {
    for (int pin : SCK_PINS) {
      // Preload the GPIO latch before enabling output. Mode 3 idles HIGH.
      gpio_set_level(static_cast<gpio_num_t>(pin), 1);
      pinMode(pin, OUTPUT);
    }
  }
  // Call with all CS lines HIGH, inside the SPI transaction, before CS LOW.
  // Only setup/acquisition own this bus; the SD task uses a separate host.
  void select(int sensor) {
    const int nextPin = SCK_PINS[sensor];
    if (nextPin == activePin) return;
    // Arduino owns the initial SCK as SPI, so use the GPIO latch directly
    // rather than digitalWrite (which requires GPIO peripheral ownership).
    gpio_set_level(static_cast<gpio_num_t>(activePin), 1);
    esp_rom_gpio_connect_out_signal(activePin, SIG_GPIO_OUT_IDX, false, false);
    esp_rom_gpio_connect_out_signal(nextPin, FSPICLK_OUT_IDX, false, false);
    activePin = nextPin;
  }
};
