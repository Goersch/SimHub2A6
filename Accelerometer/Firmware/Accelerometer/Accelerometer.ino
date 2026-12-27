#include <Arduino.h>
#include <SPI.h>
#include <esp_system.h>
#include <esp_timer.h>
#include <esp_heap_caps.h>
#include <freertos/idf_additions.h>
#include "BoardConfig.h"
#include "SensorClock.h"
#include "WireProtocol.h"
#include "Autonomous.h"
#include "Filter.h"
#include "Inclination.h"
#include "LoggerFormat.h"
#include "SampleWire.h"

#if !defined(CONFIG_IDF_TARGET_ESP32S3)
#error This wiring profile targets an ESP32-S3.
#endif

using SampleWire::Measurement;
#if defined(ARDUINO_USB_CDC_ON_BOOT) && ARDUINO_USB_CDC_ON_BOOT
constexpr bool NativeUsb = true;
#else
constexpr bool NativeUsb = false;
#endif
bool queueInPsram = false;
uint32_t queueCapacity = 1024;
volatile uint32_t queuePeak = 0;
uint32_t maxSendUs = 0, incompleteWrites = 0;
uint64_t totalTxBytes = 0, rateStartedUs = 0;
uint32_t rateBytes = 0, rateSamples = 0;
SPIClass sensorSpi(FSPI);
SensorClock sensorClock;
QueueHandle_t measurements;
TaskHandle_t acquisitionTask;
portMUX_TYPE stateMux = portMUX_INITIALIZER_UNLOCKED;
volatile uint64_t irqTime[4] = {};
volatile bool streaming = false;
volatile uint8_t sensorMask = 0;
volatile uint32_t dropped = 0;
uint32_t bootId, packetSequence = 0, sampleIndex = 0;
uint64_t clockEsp = 0, clockLeaseUntil = 0;
int64_t clockUtc = 0;
WireProtocol::Decoder commands;
SampleFilter::SensorFilter sensorFilter;

void IRAM_ATTR sensorReady(void* arg) {
  const int sensor = int(reinterpret_cast<intptr_t>(arg));
  const uint64_t now = esp_timer_get_time();
  portENTER_CRITICAL_ISR(&stateMux);
  if (!irqTime[sensor]) irqTime[sensor] = now;
  portEXIT_CRITICAL_ISR(&stateMux);
  BaseType_t woken = pdFALSE;
  vTaskNotifyGiveFromISR(acquisitionTask, &woken);
  if (woken) portYIELD_FROM_ISR();
}
uint8_t readRegister(int sensor, uint8_t reg) {
  sensorSpi.beginTransaction(SPISettings(SPI_HZ, MSBFIRST, SPI_MODE3));
  sensorClock.select(sensor);
  digitalWrite(CS_PINS[sensor], LOW);
  sensorSpi.transfer(reg | 0x80);
  uint8_t value = sensorSpi.transfer(0);
  digitalWrite(CS_PINS[sensor], HIGH); sensorSpi.endTransaction();
  return value;
}
void writeRegister(int sensor, uint8_t reg, uint8_t value) {
  sensorSpi.beginTransaction(SPISettings(SPI_HZ, MSBFIRST, SPI_MODE3));
  sensorClock.select(sensor);
  digitalWrite(CS_PINS[sensor], LOW); sensorSpi.transfer(reg); sensorSpi.transfer(value);
  digitalWrite(CS_PINS[sensor], HIGH); sensorSpi.endTransaction();
}
uint8_t scanSensors() {
  uint8_t found = 0;
  for (int sensor = 0; sensor < 4; ++sensor) {
    int sensorType = readRegister(sensor, 0);
    if (sensorType != 0xE5 && sensorType != 0xE6) continue;
    writeRegister(sensor, 0x2D, 0); writeRegister(sensor, 0x2E, 0);
    writeRegister(sensor, 0x31, 0x0B); // full resolution, +/-16 g, four-wire SPI
    writeRegister(sensor, 0x2C, ADXL_BW_RATE);
    writeRegister(sensor, 0x38, 0); writeRegister(sensor, 0x38, 0x80); // stream FIFO
    writeRegister(sensor, 0x2F, 0); // DATA_READY and overrun -> INT1
    found |= 1 << sensor;
  }
  return found;
}
void activateSensors(uint8_t mask) {
  for (int sensor = 0; sensor < 4; ++sensor) if (mask & (1 << sensor)) {
    attachInterruptArg(INT_PINS[sensor], sensorReady, reinterpret_cast<void*>(intptr_t(sensor)), RISING);
    writeRegister(sensor, 0x2E, 0x81); writeRegister(sensor, 0x2D, 0x08);
  }
}
void readAxes(int sensor, float* xyz, int16_t* raw) {
  uint8_t data[6];
  sensorSpi.beginTransaction(SPISettings(SPI_HZ, MSBFIRST, SPI_MODE3));
  sensorClock.select(sensor);
  digitalWrite(CS_PINS[sensor], LOW); sensorSpi.transfer(0x32 | 0xC0);
  for (int i = 0; i < 6; ++i) data[i] = sensorSpi.transfer(0);
  digitalWrite(CS_PINS[sensor], HIGH); sensorSpi.endTransaction();
  // ADXL345 requires >= 5 us after popping a FIFO entry before another read.
  delayMicroseconds(5);
  for (int axis = 0; axis < 3; ++axis) {
    raw[axis] = int16_t(uint16_t(data[axis * 2]) | uint16_t(data[axis * 2 + 1]) << 8);
    xyz[axis] = raw[axis] * ACCELERATION_SCALE;
  }
}
void acquire(void*) {
  uint64_t lastTime[4] = {};
  uint64_t sensorSampleIndex[4] = {};
  uint16_t activeInterval = 0;
  LoggerFormat::SampleDecimator usbDecimator;
  bool wasStreaming = false;
  for (;;) {
    uint16_t requestedFilterHz = Autonomous::filterCutoffHz();
    uint16_t requestedInterval = Autonomous::recordIntervalSamples();
    if (requestedInterval != activeInterval) {
      usbDecimator.configure(requestedInterval);
      activeInterval = requestedInterval;
    }
    // Poll as a fallback if an interrupt edge was missed. FIFO prevents stale
    // duplicate samples; interrupts provide the first sample's timestamp.
    ulTaskNotifyTake(pdTRUE, pdMS_TO_TICKS(10));
    if (Autonomous::takeSensorDetectionRequest()) {
      for (int sensor = 0; sensor < 4; ++sensor) detachInterrupt(INT_PINS[sensor]);
      portENTER_CRITICAL(&stateMux);
      sensorMask = 0;
      for (int sensor = 0; sensor < 4; ++sensor) irqTime[sensor] = 0;
      portEXIT_CRITICAL(&stateMux);
      Autonomous::sensors(0);
      for (int sensor = 0; sensor < 4; ++sensor) lastTime[sensor] = 0;
      sensorFilter.reset();
      uint8_t found = scanSensors();
      portENTER_CRITICAL(&stateMux); sensorMask = found; portEXIT_CRITICAL(&stateMux);
      activateSensors(found);
      Autonomous::completeSensorDetection(found);
    }
    for (int sensor = 0; sensor < 4; ++sensor) {
      if (!(sensorMask & (1 << sensor))) continue;
      int sensorType = readRegister(sensor, 0);
      if (sensorType != 0xE5 && sensorType != 0xE6) {
        portENTER_CRITICAL(&stateMux); sensorMask &= ~(1 << sensor); portEXIT_CRITICAL(&stateMux);
        Autonomous::sensors(sensorMask);
        continue;
      } 
      uint64_t first;
      portENTER_CRITICAL(&stateMux); first = irqTime[sensor]; irqTime[sensor] = 0; portEXIT_CRITICAL(&stateMux);
      uint8_t source = readRegister(sensor, 0x30);
      int count = readRegister(sensor, 0x39) & 0x3F;
      if (count < 1 || count > 32) continue;
      uint64_t now = esp_timer_get_time();
      const uint64_t period = 1000000 / SAMPLE_RATE_HZ;
      bool overrun = (source & 1) != 0;
      // On FIFO overrun the original oldest sample has been replaced. The
      // backfilled timestamps are estimates; flags make that loss explicit.
      bool estimated = !first || overrun || first + (count - 1) * period > now;
      if (estimated) first = now - (count - 1) * period;
      for (int i = 0; i < count; ++i) {
        Measurement sample = {};
        sample.sensor = sensor; sample.espUs = first + i * period;
        bool adjusted = sample.espUs <= lastTime[sensor];
        if (adjusted) sample.espUs = lastTime[sensor] + 1;
        lastTime[sensor] = sample.espUs;
        sample.flags = (overrun ? 2 : 0) | ((estimated || i > 0 || adjusted) ? 4 : 0);
        float xyz[3];
        readAxes(sensor, xyz, sample.raw);
        if (!sensorFilter.sensors[sensor].update(xyz, sample.espUs, requestedFilterHz, sample.dynamic, sample.angles)) continue;
        const uint64_t sensorIndex = sensorSampleIndex[sensor]++;
        Autonomous::sample(sensor, sample.espUs, sample.raw, xyz, sample.dynamic, sample.angles, sample.flags, sensorIndex);
        portENTER_CRITICAL(&stateMux);
        if (clockLeaseUntil > uint64_t(esp_timer_get_time())) {
          sample.utcUs = clockUtc + int64_t(sample.espUs) - int64_t(clockEsp); sample.flags |= 1;
        }
        bool active = streaming;
        portEXIT_CRITICAL(&stateMux);
        if (active != wasStreaming) { usbDecimator.configure(activeInterval); wasStreaming = active; }
        if (active && usbDecimator.keep(sensor, sensorIndex)) {
          sample.index = sampleIndex++;
          if (xQueueSend(measurements, &sample, 0) != pdTRUE) {
            portENTER_CRITICAL(&stateMux); dropped = dropped + 1; queuePeak = queueCapacity; portEXIT_CRITICAL(&stateMux);
          } else {
            uint32_t used = uxQueueMessagesWaiting(measurements);
            portENTER_CRITICAL(&stateMux); if (used > queuePeak) queuePeak = used; portEXIT_CRITICAL(&stateMux);
          }
        }
      }
    }
  }
}
bool sendPacket(WireProtocol::Type type, const uint8_t* payload, size_t length) {
  uint8_t frame[16 + SampleWire::HeaderBytes + BLOCK_SAMPLES * SampleWire::SampleBytes];
  WireProtocol::Writer writer(frame);
  writer.u8('A'); writer.u8('C'); writer.u8('C'); writer.u8('4');
  writer.u8(1); writer.u8(type); writer.u16(length); writer.u32(packetSequence++);
  memcpy(frame + writer.size, payload, length); writer.size += length;
  const uint32_t crc = WireProtocol::crc32(frame + 4, writer.size - 4); writer.u32(crc);
  const uint64_t started = esp_timer_get_time();
  size_t sent = 0;
  do {
    size_t n = Serial.write(frame + sent, writer.size - sent);
    sent += n; totalTxBytes += n; rateBytes += uint32_t(n);
    if (sent == writer.size) break;
    if (uint64_t(esp_timer_get_time()) - started >= 250000) break;
    delay(1);
  } while (true);
  uint32_t elapsed = uint32_t(uint64_t(esp_timer_get_time()) - started);
  if (elapsed > maxSendUs) maxSendUs = elapsed;
  if (sent != writer.size) ++incompleteWrites;
  return sent == writer.size;
}
void hello() {
  uint8_t data[24]; WireProtocol::Writer writer(data);
  writer.u32(bootId); writer.u16(SAMPLE_RATE_HZ); writer.u16(BLOCK_SAMPLES);
  writer.u8(sensorMask); writer.u8(4); writer.u16(36); writer.u32(CONFIGURATION_ID);
  writer.u16(Autonomous::recordIntervalSamples());
  writer.u8(NativeUsb ? 1 : 0); writer.u8(queueInPsram ? 1 : 0); writer.u32(SERIAL_BAUD);
  sendPacket(WireProtocol::Hello, data, sizeof(data));
}
void diagnostics(uint64_t now) {
  if (!rateStartedUs) { rateStartedUs = now; rateBytes = rateSamples = 0; return; }
  if (now - rateStartedUs < 1000000) return;
  uint32_t used = uxQueueMessagesWaiting(measurements), peak;
  portENTER_CRITICAL(&stateMux); peak = queuePeak; portEXIT_CRITICAL(&stateMux);
  if (peak < used) peak = used;
  uint8_t payload[44]; WireProtocol::Writer writer(payload);
  writer.u32(bootId); writer.u32(used); writer.u32(peak); writer.u32(queueCapacity); writer.u32(maxSendUs);
  writer.u32(uint32_t(uint64_t(rateBytes) * 1000000 / (now - rateStartedUs)));
  writer.u32(uint32_t(uint64_t(rateSamples) * 1000000 / (now - rateStartedUs)));
  writer.u8(NativeUsb ? 1 : 0); writer.u8(queueInPsram ? 1 : 0); writer.u16(Autonomous::recordIntervalSamples());
  writer.u64(totalTxBytes); writer.u32(incompleteWrites);
  rateStartedUs = now; rateBytes = rateSamples = 0;
  sendPacket(WireProtocol::TransportStats, payload, sizeof(payload));
}
void receiveCommand(WireProtocol::Type type, const uint8_t* data, size_t length) {
  const uint64_t received = esp_timer_get_time();
  if (type == WireProtocol::HelloRequest && length == 0) {
    Autonomous::hostActivity();
    portENTER_CRITICAL(&stateMux); streaming = false; portEXIT_CRITICAL(&stateMux);
    xQueueReset(measurements); hello();
  } else if (type == WireProtocol::Stop && length == 0) {
    Autonomous::hostDisconnected();
    portENTER_CRITICAL(&stateMux); streaming = false; portEXIT_CRITICAL(&stateMux);
    xQueueReset(measurements);
  } else if (type == WireProtocol::Start && length == 0) {
    Autonomous::hostActivity();
    xQueueReset(measurements);
    rateStartedUs = received; rateBytes = rateSamples = 0;
    portENTER_CRITICAL(&stateMux); streaming = clockLeaseUntil > received; portEXIT_CRITICAL(&stateMux);
  } else if (type == WireProtocol::SyncRequest && length == 4) {
    Autonomous::hostActivity();
    uint8_t reply[20]; WireProtocol::Writer writer(reply);
    writer.u32(WireProtocol::read32(data)); writer.u64(received); writer.u64(esp_timer_get_time());
    sendPacket(WireProtocol::SyncReply, reply, sizeof(reply));
  } else if (type == WireProtocol::SetClock && length == 28 && WireProtocol::read32(data + 4) == bootId) {
    uint64_t esp = WireProtocol::read64(data + 8);
    int64_t utc = int64_t(WireProtocol::read64(data + 16));
    uint32_t lease = WireProtocol::read32(data + 24);
    if (esp > received || received - esp > 2000000 || utc <= 0 || utc > 253402300799999999LL || lease < 5 || lease > 900) return;
    Autonomous::hostActivity(lease + 10);
    Autonomous::setUtc(utc + int64_t(received - esp));
    portENTER_CRITICAL(&stateMux);
    clockEsp = esp; clockUtc = utc; clockLeaseUntil = received + uint64_t(lease) * 1000000;
    portEXIT_CRITICAL(&stateMux);
    uint8_t ack[8]; WireProtocol::Writer writer(ack); writer.u32(WireProtocol::read32(data)); writer.u32(bootId);
    sendPacket(WireProtocol::ClockAck, ack, sizeof(ack));
  }
}
void setup() {
  Serial.setRxBufferSize(2048); Serial.begin(SERIAL_BAUD);
  bootId = esp_random();
  measurements = xQueueCreateWithCaps(8192, sizeof(Measurement), MALLOC_CAP_SPIRAM | MALLOC_CAP_8BIT);
  if (measurements) { queueInPsram = true; queueCapacity = 8192; }
  else measurements = xQueueCreate(queueCapacity, sizeof(Measurement));
  if (!measurements) { for (;;) delay(1000); }
  for (int i = 0; i < 4; ++i) { pinMode(CS_PINS[i], OUTPUT); digitalWrite(CS_PINS[i], HIGH); pinMode(INT_PINS[i], INPUT); }
  sensorClock.prepare();
  if (!sensorSpi.begin(SCK_PINS[0], PIN_MISO, PIN_MOSI, -1)) { for (;;) delay(1000); }
  sensorMask = scanSensors();
  Autonomous::sensors(sensorMask);
  Autonomous::begin(bootId);
  if (xTaskCreatePinnedToCore(acquire, "ADXL345", 4096, nullptr, 3, &acquisitionTask, 1) != pdPASS) { for (;;) delay(1000); }
  activateSensors(sensorMask);
}
void loop() {
  // Only loop writes to Serial, so command replies cannot interleave with blocks.
  for (int i = 0; i < 256 && Serial.available(); ++i) commands.feed(Serial.read(), receiveCommand);
  const uint64_t now = esp_timer_get_time();
  static uint64_t lastHello = 0, blockStarted = 0;
  static Measurement block[BLOCK_SAMPLES]; static uint16_t count = 0;
  portENTER_CRITICAL(&stateMux);
  if (streaming && clockLeaseUntil <= now) streaming = false;
  bool active = streaming; uint32_t lost = dropped;
  portEXIT_CRITICAL(&stateMux);
  if (!active) { count = 0; xQueueReset(measurements); }
  else {
    bool flushAnchor = false;
    Measurement next;
    while (count < BLOCK_SAMPLES && xQueuePeek(measurements, &next, 0) == pdTRUE) {
      // A time correction starts a new block so every UTC value remains exact.
      if (count && !SampleWire::compatible(block[0], next)) { flushAnchor = true; break; }
      if (xQueueReceive(measurements, &block[count], 0) != pdTRUE) break;
      if (count == 0) blockStarted = now;
      ++count;
    }
    if (count && (flushAnchor || count == BLOCK_SAMPLES || now - blockStarted >= MAX_BLOCK_AGE_US)) {
      uint8_t payload[SampleWire::HeaderBytes + BLOCK_SAMPLES * SampleWire::SampleBytes];
      size_t length = SampleWire::encode(payload, block, count, bootId, lost, SAMPLE_RATE_HZ);
      if (length && sendPacket(WireProtocol::Samples, payload, length)) rateSamples += count;
      count = 0;
    }
  }
  if (now - lastHello >= 1000000) { hello(); lastHello = now; }
  if (active) diagnostics(uint64_t(esp_timer_get_time()));
  delay(1);
}
