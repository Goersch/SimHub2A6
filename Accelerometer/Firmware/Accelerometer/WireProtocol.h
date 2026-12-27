#pragma once
#include <stddef.h>
#include <stdint.h>
#include <string.h>

namespace WireProtocol {
enum Type : uint8_t { HelloRequest = 1, Hello = 2, Start = 3, Stop = 4, SyncRequest = 5, SyncReply = 6, SetClock = 7, ClockAck = 8, Samples = 9, TransportStats = 10 };
constexpr size_t MAX_COMMAND_PAYLOAD = 64;
inline uint32_t crc32(const uint8_t* bytes, size_t count) {
  uint32_t crc = 0xffffffff;
  for (size_t i = 0; i < count; ++i) {
    crc ^= bytes[i];
    for (int bit = 0; bit < 8; ++bit) crc = (crc >> 1) ^ ((crc & 1) ? 0xedb88320u : 0);
  }
  return ~crc;
}
struct Writer {
  uint8_t* data;
  size_t size = 0;
  explicit Writer(uint8_t* buffer) : data(buffer) {}
  void u8(uint8_t value) { data[size++] = value; }
  void u16(uint16_t value) { u8(uint8_t(value)); u8(uint8_t(value >> 8)); }
  void u32(uint32_t value) { for (int i = 0; i < 4; ++i) u8(uint8_t(value >> (i * 8))); }
  void u64(uint64_t value) { for (int i = 0; i < 8; ++i) u8(uint8_t(value >> (i * 8))); }
  void f32(float value) { uint32_t bits; memcpy(&bits, &value, 4); u32(bits); }
};
inline uint32_t read32(const uint8_t* p) { return uint32_t(p[0]) | uint32_t(p[1]) << 8 | uint32_t(p[2]) << 16 | uint32_t(p[3]) << 24; }
inline uint64_t read64(const uint8_t* p) { return uint64_t(read32(p)) | uint64_t(read32(p + 4)) << 32; }

struct Decoder {
  uint8_t buffer[MAX_COMMAND_PAYLOAD + 16];
  size_t size = 0;
  template<class Callback> void feed(uint8_t value, Callback callback) {
    if (size == sizeof(buffer)) { memmove(buffer, buffer + 1, --size); }
    buffer[size++] = value;
    while (size >= 4 && memcmp(buffer, "ACC4", 4) != 0) { memmove(buffer, buffer + 1, --size); }
    if (size < 12) return;
    size_t length = buffer[6] | uint16_t(buffer[7]) << 8;
    if (buffer[4] != 1 || length > MAX_COMMAND_PAYLOAD) { memmove(buffer, buffer + 1, --size); return; }
    if (size < length + 16) return;
    if (read32(buffer + length + 12) != crc32(buffer + 4, length + 8)) { memmove(buffer, buffer + 1, --size); return; }
    callback(Type(buffer[5]), buffer + 12, length);
    size = 0;
  }
};
}
