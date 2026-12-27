#pragma once
#include "WireProtocol.h"

namespace WebLive {
constexpr uint32_t Capacity = 8192, FallbackCapacity = 1024, PageSamples = 1024;
constexpr size_t HeaderBytes = 24, RecordBytes = 40;
struct Entry {
  uint64_t us;
  uint32_t sequence;
  float dynamic[3], angles[3];
  uint8_t sensor, flags;
};
struct Window {
  uint32_t begin, next, count;
  bool gap, more;
};
// Acquisition and readers protect short individual accesses with the caller's mux.
class History {
  Entry* entries;
  uint32_t capacity, next = 0, filled = 0;
public:
  History(Entry* storage, uint32_t size) : entries(storage), capacity(size) {}
  void configure(Entry* storage, uint32_t size, uint32_t first = 0) {
    entries = storage; capacity = size; next = first; filled = 0;
  }
  uint32_t push(uint8_t sensor, uint64_t us, const float dynamic[3], const float angles[3], uint8_t flags) {
    Entry& entry = entries[next % capacity];
    entry.us = us; entry.sequence = next; entry.sensor = sensor; entry.flags = flags;
    memcpy(entry.dynamic, dynamic, sizeof(entry.dynamic)); memcpy(entry.angles, angles, sizeof(entry.angles));
    if (filled < capacity) ++filled;
    return next++;
  }
  Window window(uint32_t after) const {
    const bool gap = next - after > filled;
    if (gap) after = next - filled;
    uint32_t count = next - after;
    if (count > PageSamples) count = PageSamples;
    return {after, after + count, count, gap, after + count != next};
  }
  bool copy(uint32_t sequence, Entry& out) const {
    if (next - sequence == 0 || next - sequence > filled) return false;
    out = entries[sequence % capacity];
    return out.sequence == sequence;
  }
};
inline void header(uint8_t* out, uint32_t boot, const Window& window, uint16_t count, uint16_t rate, bool gap) {
  WireProtocol::Writer writer(out);
  writer.u8('A'); writer.u8('C'); writer.u8('W'); writer.u8('L');
  writer.u16(1); writer.u16(uint16_t(RecordBytes)); writer.u32(boot); writer.u32(window.next);
  writer.u16(count); writer.u16(rate); writer.u32((gap ? 1U : 0U) | (window.more ? 2U : 0U));
}
inline void encode(uint8_t* out, const Entry& entry) {
  WireProtocol::Writer writer(out);
  writer.u32(entry.sequence); writer.u8(entry.sensor); writer.u8(entry.flags); writer.u16(0); writer.u64(entry.us);
  for (float value : entry.dynamic) writer.f32(value);
  for (float value : entry.angles) writer.f32(value);
}
}
