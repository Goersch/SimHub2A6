#include <assert.h>
#include <stdio.h>
#include <vector>

using gpio_num_t = int;
constexpr int OUTPUT = 3;
constexpr int SIG_GPIO_OUT_IDX = 256;
constexpr int FSPICLK_OUT_IDX = 101;
#define GPIO_IS_VALID_OUTPUT_GPIO(pin) ((pin) >= 0 && (pin) <= 48 && ((pin) <= 21 || (pin) >= 26))
int levels[49] = {}, routes[49] = {}, modes[49] = {};
std::vector<int> connections;
void gpio_set_level(gpio_num_t pin, int level) { levels[pin] = level; }
void pinMode(int pin, int mode) { modes[pin] = mode; routes[pin] = SIG_GPIO_OUT_IDX; }
void esp_rom_gpio_connect_out_signal(int pin, int signal, bool invert, bool enableInvert) {
  assert(!invert && !enableInvert);
  routes[pin] = signal;
  connections.push_back(pin);
  // Break-before-make: at most one clock is ever routed, including mid-switch.
  int clocks = 0;
  for (int route : routes) if (route == FSPICLK_OUT_IDX) ++clocks;
  assert(clocks <= 1);
}
#include "SensorClock.h"

int main() {
  const int expected[4] = {46, 3, 38, 12};
  SensorClock clock;
  clock.prepare();
  for (int i = 0; i < 4; ++i) {
    assert(SCK_PINS[i] == expected[i]);
    assert(modes[expected[i]] == OUTPUT && levels[expected[i]] == 1);
  }
  // Simulate SPIClass::begin attaching the initial FSPI SCK.
  esp_rom_gpio_connect_out_signal(SCK_PINS[0], FSPICLK_OUT_IDX, false, false);
  for (int sensor : {0, 0, 1, 2, 3, 0, 3, 1, 1, 2, 0}) {
    const size_t before = connections.size();
    const bool alreadySelected = routes[SCK_PINS[sensor]] == FSPICLK_OUT_IDX;
    clock.select(sensor);
    assert(connections.size() == before + (alreadySelected ? 0 : 2));
    for (int i = 0; i < 4; ++i) {
      assert(routes[SCK_PINS[i]] == (i == sensor ? FSPICLK_OUT_IDX : SIG_GPIO_OUT_IDX));
      assert(levels[SCK_PINS[i]] == 1);
    }
  }
  puts("Sensor clock routing tests passed.");
}
