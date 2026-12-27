#include "../Accelerometer/WebLive.h"
#include <assert.h>
#include <stdio.h>
#include <vector>

int main() {
  using namespace WebLive;
  std::vector<Entry> storage(Capacity);
  History history(storage.data(), Capacity);
  Window empty = history.window(0);
  assert(empty.count == 0 && !empty.gap && !empty.more);
  assert(history.window(9999).count == 0); // A restarted device never invents old records.
  float dynamic[3] = {0, 0, 0}, angles[3] = {0, 0, 90};
  uint32_t cursor = 0, generated = 0, received = 0;
  // 300 ms between requests previously overwrote the entire 160 ms history.
  // Every original 800 Hz sample from all four sensors must now be returned.
  for (unsigned request = 0; request < 40; ++request) {
    for (unsigned i = 0; i < 960; ++i) {
      dynamic[0] = float(generated);
      history.push(uint8_t(generated % 4), 1000000 + (generated / 4) * 1250ULL, dynamic, angles, 4);
      ++generated;
    }
    Window window = history.window(cursor);
    assert(!window.gap && !window.more && window.count == 960);
    for (uint32_t pos = window.begin; pos != window.next; ++pos) {
      Entry value; assert(history.copy(pos, value));
      assert(value.sequence == received && value.dynamic[0] == float(received));
      ++received;
    }
    cursor = window.next;
  }
  assert(received == generated);
  // A two-second delayed client catches up through bounded immediate pages.
  for (unsigned i = 0; i < 6400; ++i) { history.push(0, 1, dynamic, angles, 0); ++generated; }
  Window window = history.window(cursor);
  assert(window.count == PageSamples && window.more && !window.gap);
  unsigned pages = 0;
  do {
    window = history.window(cursor); assert(!window.gap);
    for (uint32_t pos = window.begin; pos != window.next; ++pos) { Entry value; assert(history.copy(pos, value)); ++received; }
    cursor = window.next; ++pages;
  } while (window.more);
  assert(pages == 7 && received == generated);
  // Genuine overrun remains explicit. Cursor advances only by the returned page.
  for (unsigned i = 0; i < Capacity + 37; ++i) history.push(0, 1, dynamic, angles, 0);
  window = history.window(cursor);
  assert(window.gap && window.more && window.count == PageSamples && window.begin == cursor + 37);
  Entry value; assert(!history.copy(cursor, value));
  history.configure(storage.data(), Capacity, 0xfffffff0U); cursor = 0xfffffff0U;
  for (unsigned i = 0; i < 32; ++i) history.push(0, i, dynamic, angles, 0);
  window = history.window(cursor);
  assert(!window.gap && !window.more && window.count == 32 && window.next == 16);
  for (uint32_t pos = window.begin; pos != window.next; ++pos) assert(history.copy(pos, value));
  Entry fallback[FallbackCapacity]; history.configure(fallback, FallbackCapacity);
  for (unsigned i = 0; i < FallbackCapacity + 1; ++i) history.push(0, i, dynamic, angles, 0);
  assert(history.window(0).gap && history.window(0).begin == 1);

  // Independent Python struct fixture also decoded by the real web JavaScript.
  const uint8_t expected[] = {
    0x41,0x43,0x57,0x4c,0x01,0x00,0x28,0x00,0x78,0x56,0x34,0x12,
    0x2c,0x00,0x00,0x00,0x02,0x00,0x20,0x03,0x03,0x00,0x00,0x00,
    0x2a,0x00,0x00,0x00,0x02,0x04,0x00,0x00,0x40,0x4b,0x4c,0x00,
    0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x3e,0x00,0x00,0x80,0xbe,
    0x00,0x00,0x00,0x3f,0x00,0x00,0x48,0x41,0x00,0x00,0x34,0xc2,
    0x00,0x00,0xb4,0x42,0x2b,0x00,0x00,0x00,0x03,0x02,0x00,0x00,
    0x5e,0x46,0x4c,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x80,0xbf,
    0x00,0x00,0x00,0x40,0x00,0x00,0x40,0xc0,0x00,0x00,0x40,0xc1,
    0x00,0x00,0x08,0x42,0x00,0x00,0x60,0xc2
  };
  Entry entries[2] = {};
  entries[0].sequence = 42; entries[0].sensor = 2; entries[0].flags = 4; entries[0].us = 5000000;
  entries[0].dynamic[0] = .125f; entries[0].dynamic[1] = -.25f; entries[0].dynamic[2] = .5f;
  entries[0].angles[0] = 12.5f; entries[0].angles[1] = -45; entries[0].angles[2] = 90;
  entries[1].sequence = 43; entries[1].sensor = 3; entries[1].flags = 2; entries[1].us = 4998750;
  entries[1].dynamic[0] = -1; entries[1].dynamic[1] = 2; entries[1].dynamic[2] = -3;
  entries[1].angles[0] = -12; entries[1].angles[1] = 34; entries[1].angles[2] = -56;
  uint8_t buffer[HeaderBytes + 2 * RecordBytes];
  Window fixture = {42, 44, 2, true, true};
  header(buffer, 0x12345678, fixture, 2, 800, true);
  encode(buffer + HeaderBytes, entries[0]); encode(buffer + HeaderBytes + RecordBytes, entries[1]);
  assert(sizeof(buffer) == sizeof(expected) && memcmp(buffer, expected, sizeof(buffer)) == 0);
  puts("PASS: web live buffering, delayed requests, bounded catch-up, real gaps, counter wrap and independent binary fixture");
}
