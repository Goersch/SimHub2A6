#include "../Accelerometer/SdMount.h"
#include <assert.h>
#include <stdio.h>
#include <string.h>
#include <vector>

struct Backend {
  bool busLive = false, busDirty = false, cardLive = false;
  bool spiOk = true, cardOk = true, probeOk = true, directoryOk = true;
  unsigned mountFailures = 0, mountCalls = 0, busCalls = 0, directoryCalls = 0, waits = 0;
  uint32_t probeFailAbove = 0;
  SdMount::Filesystem fs = {0, true, true};
  std::vector<uint32_t> clocks;
  std::vector<SdMount::Report> reports;
  void endCard() { cardLive = false; }
  void endBus() { assert(!cardLive); busLive = busDirty = false; }
  bool beginBus() { assert(!busDirty); busDirty = true; ++busCalls; busLive = spiOk; return spiOk; }
  bool beginCard(uint32_t hz, bool format) {
    assert(busLive && !format); // Never format an existing card during detection.
    clocks.push_back(hz); ++mountCalls;
    cardLive = mountCalls > mountFailures; return cardLive;
  }
  bool hasCard() { assert(cardLive); return cardOk; }
  SdMount::Filesystem filesystem() { assert(cardLive); return fs; }
  bool probe() { return probeOk && (!probeFailAbove || clocks.back() <= probeFailAbove); }
  bool ensureDirectory() { ++directoryCalls; return directoryOk; }
  void waitRetry() { ++waits; }
  void publish(const SdMount::Report& report) { reports.push_back(report); }
};
int main() {
  using namespace SdMount;
  Backend first;
  Report result = detect(first, 9000000);
  assert(result.failure == Failure::None && result.hz == 9000000 && result.attempts == 1);
  assert(first.busCalls == 1 && first.cardLive && first.directoryCalls == 1);
  Backend stale;
  stale.busLive = stale.busDirty = stale.cardLive = true;
  result = detect(stale, 9000000);
  assert(result.failure == Failure::None); // A remount resets both card and SPI state first.
  Backend retry; retry.mountFailures = 1;
  result = detect(retry, 9000000);
  assert(result.failure == Failure::None && result.hz == 4000000 && result.attempts == 2);
  assert(retry.clocks == std::vector<uint32_t>({9000000,4000000}) && retry.waits == 1);
  Backend unreadable; unreadable.probeFailAbove = 1000000;
  result = detect(unreadable, 9000000);
  assert(result.failure == Failure::None && result.hz == 1000000 && result.attempts == 3);
  Backend spi; spi.spiOk = false;
  result = detect(spi, 9000000);
  assert(result.failure == Failure::Spi && spi.mountCalls == 0 && !spi.busDirty);
  assert(!strcmp(state(result.failure), "sd_spi_error"));
  Backend mount; mount.mountFailures = 99;
  result = detect(mount, 9000000);
  assert(result.failure == Failure::Mount && !strcmp(state(result.failure), "sd_mount_error"));
  assert(mount.clocks.size() == 3 && !mount.cardLive && !mount.busLive);
  Backend noCard; noCard.cardOk = false;
  result = detect(noCard, 9000000);
  assert(result.failure == Failure::Card && !strcmp(state(result.failure), "sd_missing"));
  Backend filesystem; filesystem.fs = {3, false, false};
  result = detect(filesystem, 9000000);
  assert(result.failure == Failure::Filesystem && result.fatfs == 3 && filesystem.directoryCalls == 0);
  Backend format; format.fs = {0, true, false};
  result = detect(format, 9000000);
  assert(result.failure == Failure::Format && result.attempts == 1 && format.directoryCalls == 0);
  Backend probe; probe.probeOk = false;
  result = detect(probe, 9000000);
  assert(result.failure == Failure::Probe && probe.directoryCalls == 0);
  Backend directory; directory.directoryOk = false;
  result = detect(directory, 9000000);
  assert(result.failure == Failure::Directory && result.attempts == 1 && !directory.cardLive);
  Backend low; low.mountFailures = 99;
  result = detect(low, 1000000);
  assert(result.attempts == 1); // No duplicate retries at the same clock.
  puts("PASS: SD bus reset, checked pin initialization, bounded clock fallback, mount/FatFs/probe diagnostics and no formatting");
}
