#ifdef _WIN32
#include <time.h>
static tm* gmtime_r(const time_t* seconds, tm* result) { return gmtime_s(result, seconds) ? nullptr : result; }
#endif
#include "../Accelerometer/DailyArchive.h"
#include "../Accelerometer/FileListing.h"
#include <assert.h>
#include <vector>

static void write(const char* path, const std::string& data) {
  FILE* f = fopen(path, "wb"); assert(f);
  assert(fwrite(data.data(), 1, data.size(), f) == data.size()); assert(!fclose(f));
}
static std::string read(const char* path) {
  FILE* f = fopen(path, "rb"); assert(f);
  std::string result; char data[4096]; size_t n;
  while ((n = fread(data, 1, sizeof(data), f)) != 0) result.append(data, n);
  assert(!ferror(f)); fclose(f); return result;
}
int main() {
  using namespace DailyArchive;
  const char* archive = "2026-12-24.tar";
  for (const char* path : {archive, "2026-12-24.tar.tmp", "2026-12-24.tar.bak", "a.csv", "b.csv", "c.csv"}) remove(path);
  assert(day(0) == -1 && day(315532800) == -1);
  assert(emptyLog("boot_1234.log", false, 0));
  assert(!emptyLog("boot_1234.log", false, 1));
  assert(!emptyLog("boot_1234.log", true, 0));
  assert(!emptyLog("empty.csv", false, 0));
  const int64_t today = 1798156800; // 2026-12-25 00:00:00 UTC.
  assert(!logRotationDue(day(today - 1), today - 1));
  assert(logRotationDue(day(today - 1), today)); // Rotate at UTC midnight.
  assert(!logRotationDue(day(today), today + 86399)); // One file throughout the day.
  assert(logRotationDue(day(today), today + 3 * 86400)); // Time jump/catch-up.
  assert(logRotationDue(day(today), today - 86400)); // Backward date correction.
  assert(!logRotationDue(-1, today)); // First synchronization anchors the boot log.
  assert(!logRotationDue(day(today), 0));
  const int64_t cutoff = today - 30 * 86400;
  assert(expiredLog("boot_old.log", false, false, cutoff, today));
  assert(expiredLog("boot_old.log", false, false, cutoff + 86399, today));
  assert(expiredLog("boot_older.log", false, false, cutoff - 86400, today));
  assert(!expiredLog("boot_recent.log", false, false, cutoff + 86400, today));
  assert(!expiredLog("boot_old.log", false, false, cutoff, today - 1)); // Before midnight.
  assert(!expiredLog("boot_old.log", false, true, cutoff, today)); // Active log is protected.
  assert(!expiredLog("boot_old.log", true, false, cutoff, today));
  assert(!expiredLog("other.csv", false, false, cutoff, today));
  assert(!expiredLog("boot_unknown.log", false, false, 315532800, today));
  assert(!expiredLog("boot_old.log", false, false, cutoff, 0));
  assert(!expiredLog("boot_future.log", false, false, today + 86400, today));
  assert(day(1798156799) + 1 == day(1798156800)); // UTC midnight.
  assert(LoggerFormat::validArchiveName(archive));
  for (const char* invalid : {"../2026-12-24.tar", "2026-12-24.tar.tmp", "2026-1-24.tar", "202x-12-24.tar"})
    assert(!LoggerFormat::validArchiveName(invalid));
  assert(FileListing::dateKey(archive, 0) == 20261224000000ULL);
  char selection[ArchiveFormat::MaxFiles][ArchiveFormat::NameSize];
  std::string body = "files=2026-12-24.tar,a.csv";
  assert(ArchiveFormat::selection(body.data(), body.size(), selection) == 2);
  std::vector<std::string> files = {"a.csv", "b.csv"};
  auto enumerate = [&](auto visit) {
    for (const auto& path : files) if (exists(path) && !visit(path.c_str(), path, 1798070400)) return false;
    return true;
  };
  std::string a(513, 'a'), b(8193, 'b'); a[3] = 0;
  write("a.csv", a); write("b.csv", b);
  assert(create(archive, enumerate));
  assert(!exists("a.csv") && !exists("b.csv"));
  std::string first = read(archive);
  assert(first.size() == 512 + 1024 + 512 + 8704 + 1024);
  // Simulate power failure after publication, before source deletion.
  write("a.csv", a); write("b.csv", b);
  assert(create(archive, enumerate));
  assert(read(archive) == first && !exists("a.csv") && !exists("b.csv"));
  // Conflicting same-name source must survive, and the archive stays unchanged.
  write("a.csv", std::string(513, 'x'));
  assert(!create(archive, enumerate));
  assert(exists("a.csv") && read(archive) == first); remove("a.csv");
  // An enumeration/read failure cannot publish or delete any sources.
  write("c.csv", "late file"); files = {"c.csv"};
  assert(!create(archive, [&](auto visit) { enumerate(visit); return false; }));
  assert(exists("c.csv") && read(archive) == first);
  // Recover the old archive if publication was interrupted between renames.
  assert(!rename(archive, "2026-12-24.tar.bak"));
  write("2026-12-24.tar.tmp", "interrupted output");
  assert(create(archive, enumerate));
  assert(!exists("c.csv") && !exists("2026-12-24.tar.bak"));
  std::string complete = read(archive);
  assert(complete.substr(0, first.size() - 1024) == first.substr(0, first.size() - 1024));
  // A corrupt old archive must never consume source CSVs.
  write("c.csv", "late file"); write(archive, "broken");
  assert(!create(archive, enumerate)); assert(exists("c.csv") && read(archive) == "broken");
  remove("c.csv"); write(archive, complete);
  puts("Daily archive tests passed.");
}
