#pragma once
#include <stdint.h>

namespace SdMount {
enum class Step { Spi, Mount, Card, Filesystem, Probe, Directory, Ready };
enum class Failure { None, Spi, Mount, Card, Filesystem, Format, Probe, Directory };
struct Report {
  Step step = Step::Spi;
  Failure failure = Failure::Mount;
  uint32_t attempts = 0, hz = 0;
  int fatfs = -1;
};
struct Filesystem { int result; bool valid, fat32; };
inline const char* stepName(Step step) {
  switch (step) {
    case Step::Spi: return "spi";
    case Step::Mount: return "mount";
    case Step::Card: return "card";
    case Step::Filesystem: return "filesystem";
    case Step::Probe: return "probe";
    case Step::Directory: return "directory";
    default: return "ready";
  }
}
inline const char* state(Failure failure) {
  switch (failure) {
    case Failure::None: return "sd_ready";
    case Failure::Spi: return "sd_spi_error";
    case Failure::Mount: return "sd_mount_error";
    case Failure::Card: return "sd_missing";
    case Failure::Filesystem: return "sd_filesystem_error";
    case Failure::Format: return "sd_fat32";
    case Failure::Probe: return "sd_probe_error";
    default: return "sd_error";
  }
}
template<class Backend>
Report detect(Backend& backend, uint32_t preferredHz) {
  Report report;
  const uint32_t clocks[] = {preferredHz, preferredHz < 4000000 ? preferredHz : 4000000,
                            preferredHz < 1000000 ? preferredHz : 1000000};
  for (unsigned attempt = 0; attempt < 3; ++attempt) {
    if (attempt && clocks[attempt] == clocks[attempt - 1]) continue;
    backend.endCard(); backend.endBus(); // SD.end alone leaves SPI pin/host state alive.
    report.hz = clocks[attempt]; ++report.attempts; report.fatfs = -1;
    report.step = Step::Spi; backend.publish(report);
    if (!backend.beginBus()) report.failure = Failure::Spi;
    else {
      report.step = Step::Mount; backend.publish(report);
      if (!backend.beginCard(report.hz, false)) report.failure = Failure::Mount;
      else {
        report.step = Step::Card; backend.publish(report);
        if (!backend.hasCard()) report.failure = Failure::Card;
        else {
          report.step = Step::Filesystem; backend.publish(report);
          const Filesystem fs = backend.filesystem(); report.fatfs = fs.result;
          if (fs.result != 0 || !fs.valid) report.failure = Failure::Filesystem;
          else if (!fs.fat32) report.failure = Failure::Format;
          else {
            report.step = Step::Probe; backend.publish(report);
            if (!backend.probe()) report.failure = Failure::Probe;
            else {
              report.step = Step::Directory; backend.publish(report);
              if (!backend.ensureDirectory()) report.failure = Failure::Directory;
              else { report.step = Step::Ready; report.failure = Failure::None; backend.publish(report); return report; }
            }
          }
        }
      }
    }
    backend.publish(report);
    backend.endCard(); backend.endBus();
    if (report.failure == Failure::Format || report.failure == Failure::Directory) break;
    if (attempt < 2) backend.waitRetry();
  }
  return report;
}
}
