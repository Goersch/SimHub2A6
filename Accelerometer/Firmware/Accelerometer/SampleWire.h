#pragma once
#include "WireProtocol.h"
#include <limits.h>

namespace SampleWire {
constexpr size_t HeaderBytes = 28, SampleBytes = 40;
struct Measurement {
  uint8_t sensor, flags;
  uint32_t index;
  uint64_t espUs;
  int64_t utcUs;
  int16_t raw[3];
  float dynamic[3], angles[3];
};
inline bool delta(uint64_t us, uint64_t origin, int32_t& result) {
  if (us >= origin) {
    if (us - origin > INT32_MAX) return false;
    result = int32_t(us - origin);
  } else {
    if (origin - us > uint64_t(INT32_MAX) + 1) return false;
    result = int32_t(-int64_t(origin - us));
  }
  return true;
}
inline bool compatible(const Measurement& first, const Measurement& next) {
  int32_t dt;
  if (!delta(next.espUs, first.espUs, dt) || ((first.flags ^ next.flags) & 1)) return false;
  return !(first.flags & 1) || next.utcUs - first.utcUs == dt;
}
inline size_t encode(uint8_t* out, const Measurement* samples, unsigned count,
                     uint32_t boot, uint32_t dropped, uint16_t rate) {
  if (!count || count > 32) return 0;
  WireProtocol::Writer writer(out);
  writer.u32(boot); writer.u32(dropped); writer.u16(uint16_t(count)); writer.u16(rate);
  writer.u64(samples[0].espUs); writer.u64(uint64_t(samples[0].utcUs));
  for (unsigned i = 0; i < count; ++i) {
    int32_t dt;
    if (!compatible(samples[0], samples[i]) || !delta(samples[i].espUs, samples[0].espUs, dt)) return 0;
    writer.u8(samples[i].sensor); writer.u8(samples[i].flags); writer.u32(samples[i].index);
    writer.u32(uint32_t(dt));
    for (unsigned axis = 0; axis < 3; ++axis) writer.u16(uint16_t(samples[i].raw[axis]));
    for (unsigned axis = 0; axis < 3; ++axis) writer.f32(samples[i].dynamic[axis]);
    for (unsigned axis = 0; axis < 3; ++axis) writer.f32(samples[i].angles[axis]);
  }
  return writer.size;
}
}
