#include "SystemUsage.h"
#include <esp_timer.h>
#include <esp_heap_caps.h>
#include <freertos/FreeRTOS.h>
#include <freertos/task.h>
#include <freertos/idf_additions.h>

namespace SystemUsage {
namespace {
portMUX_TYPE mux = portMUX_INITIALIZER_UNLOCKED;
ResourceStats::Snapshot latest;
void monitor(void*) {
  ResourceStats::CpuMeter cpu;
  TickType_t wake = xTaskGetTickCount();
  for (;;) {
    ResourceStats::Snapshot next;
    next.sampledUs = uint64_t(esp_timer_get_time());
#if configGENERATE_RUN_TIME_STATS && defined(CONFIG_FREERTOS_RUN_TIME_STATS_USING_ESP_TIMER) && (!defined(CONFIG_FREERTOS_SMP) || !CONFIG_FREERTOS_SMP) && INCLUDE_xTaskGetIdleTaskHandle
    const uint32_t idle[2] = {uint32_t(ulTaskGetIdleRunTimeCounterForCore(0)), uint32_t(ulTaskGetIdleRunTimeCounterForCore(1))};
    next.cpuValid = cpu.update(next.sampledUs, idle);
    next.cpu[0] = cpu.percent[0]; next.cpu[1] = cpu.percent[1];
#else
    // Other SDK configurations report unavailable CPU values instead of estimates.
    (void)cpu;
#endif
    constexpr uint32_t Internal = MALLOC_CAP_INTERNAL | MALLOC_CAP_8BIT;
    constexpr uint32_t External = MALLOC_CAP_SPIRAM | MALLOC_CAP_8BIT;
    next.ramTotal = heap_caps_get_total_size(Internal); next.ramFree = heap_caps_get_free_size(Internal);
    next.psramTotal = heap_caps_get_total_size(External); next.psramFree = heap_caps_get_free_size(External);
    portENTER_CRITICAL(&mux); latest = next; portEXIT_CRITICAL(&mux);
    vTaskDelayUntil(&wake, pdMS_TO_TICKS(1000));
  }
}
}
bool begin() { return xTaskCreatePinnedToCore(monitor, "System-usage", 2048, nullptr, 1, nullptr, 0) == pdPASS; }
ResourceStats::Snapshot snapshot() {
  portENTER_CRITICAL(&mux); ResourceStats::Snapshot result = latest; portEXIT_CRITICAL(&mux);
  return result;
}
}
