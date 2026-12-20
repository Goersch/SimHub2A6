#include "../Accelerometer/WireProtocol.h"
#include <assert.h>
#include <stdio.h>
#include <vector>

int main() {
  using namespace WireProtocol;
  const uint8_t digits[] = "123456789";
  assert(crc32(digits, 9) == 0xCBF43926);
  // Independent Python struct/zlib fixture also consumed by the C# tests.
  const uint8_t expected[] = {
    0x41,0x43,0x43,0x34,0x01,0x09,0x3a,0x00,0x2a,0x00,0x00,0x00,
    0x78,0x56,0x34,0x12,0x02,0x00,0x00,0x00,0x01,0x00,0xc8,0x00,
    0x02,0x03,0x07,0x00,0x00,0x00,0x40,0x4b,0x4c,0x00,0x00,0x00,
    0x00,0x00,0x00,0x00,0x38,0x9b,0x78,0x62,0x06,0x00,0x00,0x00,
    0xa0,0x3f,0x00,0x00,0x20,0xc0,0x0a,0xe8,0x1c,0x41,
    0x00,0x00,0xa0,0x3f,0x00,0x00,0x20,0xc0,0x0a,0xe8,0x1c,0x41,
    0x52,0x31,0x1d,0xcf
  };
  uint8_t frame[sizeof(expected)] = {};
  Writer writer(frame);
  writer.u8('A'); writer.u8('C'); writer.u8('C'); writer.u8('4');
  writer.u8(1); writer.u8(Samples); writer.u16(46); writer.u32(42);
  writer.u32(0x12345678); writer.u32(2); writer.u16(1); writer.u16(200);
  writer.u8(2); writer.u8(3); writer.u32(7); writer.u64(5000000);
  writer.u64(1797120000000000ULL); writer.f32(1.25f); writer.f32(-2.5f); writer.f32(9.80665f);
  writer.f32(1.25f); writer.f32(-2.5f); writer.f32(9.80665f);
  writer.u32(crc32(frame + 4, writer.size - 4));
  assert(writer.size == sizeof(expected));
  assert(memcmp(frame, expected, sizeof(expected)) == 0);
  assert(read64(frame + 38) == 1797120000000000ULL);

  int delivered = 0;
  Decoder decoder;
  auto receive = [&](Type type, const uint8_t* payload, size_t length) {
    assert(type == Samples && length == 58);
    assert(read32(payload) == 0x12345678);
    ++delivered;
  };
  const char* boot = "ESP-ROM boot text\r\n";
  for (const char* p = boot; *p; ++p) decoder.feed(uint8_t(*p), receive);
  std::vector<uint8_t> corrupt(expected, expected + sizeof(expected));
  corrupt[30] ^= 0x80;
  for (uint8_t value : corrupt) decoder.feed(value, receive);
  for (uint8_t value : expected) decoder.feed(value, receive);
  for (uint8_t value : expected) decoder.feed(value, receive);
  assert(delivered == 2);
  puts("PASS: firmware wire encoding, independent CRC vector, decoder fragmentation and corruption recovery");
}
