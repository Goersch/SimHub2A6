#include "../Accelerometer/WireProtocol.h"
#include "../Accelerometer/Inclination.h"
#include "../Accelerometer/SampleWire.h"
#include <assert.h>
#include <stdio.h>
#include <vector>

int main() {
  using namespace WireProtocol;
  const float gravity[3] = {0, 0, 9.80665f};
  float angles[3] = {};
  Inclination::fromAcceleration(gravity, angles);
  assert(angles[0] == 0 && angles[1] == 0 && angles[2] == 90);
  const float diagonal[3] = {1, 0, 1};
  Inclination::fromAcceleration(diagonal, angles);
  assert(angles[0] > 44.9f && angles[0] < 45.1f && angles[1] == 0 &&
         angles[2] > 44.9f && angles[2] < 45.1f);
  const uint8_t digits[] = "123456789";
  assert(crc32(digits, 9) == 0xCBF43926);
  // Independent Python struct/zlib fixture also consumed by the C# tests.
  const uint8_t expected[] = {
    0x41,0x43,0x43,0x34,0x01,0x09,0x44,0x00,0x2a,0x00,0x00,0x00,
    0x78,0x56,0x34,0x12,0x02,0x00,0x00,0x00,0x01,0x00,0xc8,0x00,
    0x40,0x4b,0x4c,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x38,0x9b,
    0x78,0x62,0x06,0x00,0x02,0x03,0x07,0x00,0x00,0x00,0x00,0x00,
    0x00,0x00,0x20,0x00,0xbf,0xff,0x00,0x01,0x00,0x00,0x00,0x3e,
    0x00,0x00,0x80,0xbe,0x00,0x00,0x00,0x3f,0x00,0x00,0x48,0x41,
    0x00,0x00,0x34,0xc2,0x00,0x00,0xb4,0x42,0x3c,0x73,0xdb,0x42
  };
  uint8_t frame[sizeof(expected)] = {};
  Writer writer(frame);
  writer.u8('A'); writer.u8('C'); writer.u8('C'); writer.u8('4');
  writer.u8(1); writer.u8(Samples); writer.u16(68); writer.u32(42);
  SampleWire::Measurement sample = {};
  sample.sensor = 2; sample.flags = 3; sample.index = 7; sample.espUs = 5000000; sample.utcUs = 1797120000000000LL;
  sample.raw[0] = 32; sample.raw[1] = -65; sample.raw[2] = 256;
  sample.dynamic[0] = .125f; sample.dynamic[1] = -.25f; sample.dynamic[2] = .5f;
  sample.angles[0] = 12.5f; sample.angles[1] = -45; sample.angles[2] = 90;
  writer.size += SampleWire::encode(frame + writer.size, &sample, 1, 0x12345678, 2, 200);
  writer.u32(crc32(frame + 4, writer.size - 4));
  assert(writer.size == sizeof(expected));
  assert(memcmp(frame, expected, sizeof(expected)) == 0);
  assert(read64(frame + 24) == 5000000);
  assert(read64(frame + 32) == 1797120000000000ULL);
  SampleWire::Measurement samples[2] = {sample, sample};
  samples[1].espUs -= 1250; samples[1].utcUs -= 1250; samples[1].sensor = 3; ++samples[1].index;
  samples[1].raw[0] = INT16_MIN; samples[1].raw[1] = INT16_MAX;
  uint8_t grouped[SampleWire::HeaderBytes + 2 * SampleWire::SampleBytes];
  assert(SampleWire::compatible(samples[0], samples[1]));
  assert(SampleWire::encode(grouped, samples, 2, 1, 0, 800) == sizeof(grouped));
  assert(int32_t(read32(grouped + SampleWire::HeaderBytes + SampleWire::SampleBytes + 6)) == -1250);
  ++samples[1].utcUs;
  assert(!SampleWire::compatible(samples[0], samples[1])); // Clock correction flushes the current block.
  samples[1].flags &= ~1;
  assert(!SampleWire::compatible(samples[0], samples[1]));
  int32_t dt;
  assert(SampleWire::delta(1ULL << 48, (1ULL << 48) + 1250, dt) && dt == -1250);
  assert(!SampleWire::delta(0, 1ULL << 32, dt));
  assert(!SampleWire::delta(1ULL << 32, 0, dt));
  assert(SampleWire::delta(0, 1ULL << 31, dt) && dt == INT32_MIN);

  int delivered = 0;
  Decoder decoder;
  auto receive = [&](Type type, const uint8_t* payload, size_t length) {
    assert(type == SetClock && length == 28);
    assert(read32(payload) == 0x12345678);
    ++delivered;
  };
  // The firmware decoder accepts commands (up to 64 bytes), not sample blocks.
  uint8_t command[44] = {};
  Writer commandWriter(command);
  commandWriter.u8('A'); commandWriter.u8('C'); commandWriter.u8('C'); commandWriter.u8('4');
  commandWriter.u8(1); commandWriter.u8(SetClock); commandWriter.u16(28); commandWriter.u32(1);
  commandWriter.u32(0x12345678); commandWriter.u32(1); commandWriter.u64(5000000);
  commandWriter.u64(1797120000000000ULL); commandWriter.u32(90);
  commandWriter.u32(crc32(command + 4, commandWriter.size - 4));
  const char* boot = "ESP-ROM boot text\r\n";
  for (const char* p = boot; *p; ++p) decoder.feed(uint8_t(*p), receive);
  for (uint8_t value : expected) decoder.feed(value, receive);
  assert(delivered == 0); // Sample packets exceed the firmware command limit.
  std::vector<uint8_t> corrupt(command, command + sizeof(command));
  corrupt[30] ^= 0x80;
  for (uint8_t value : corrupt) decoder.feed(value, receive);
  for (uint8_t value : command) decoder.feed(value, receive);
  for (uint8_t value : command) decoder.feed(value, receive);
  assert(delivered == 2);
  puts("PASS: firmware wire encoding, independent CRC vector, decoder fragmentation and corruption recovery");
}
