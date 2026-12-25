#pragma once
#include "ArchiveFormat.h"
#include <string>
#include <sys/stat.h>
#include <errno.h>
#ifdef _WIN32
#include <io.h>
#else
#include <unistd.h>
#endif

namespace DailyArchive {
constexpr int64_t EarliestTime = 1577836800; // Ignore unset FAT/system clocks (before 2020).
// Let embedded callers yield during long SD transfers without a host dependency.
inline void (*&progress())() { static void (*callback)() = nullptr; return callback; }
inline void cooperate() { if (progress()) progress()(); }
inline int64_t day(int64_t seconds) { return seconds >= EarliestTime ? seconds / 86400 : -1; }
inline bool logRotationDue(int64_t openedDay, int64_t now) {
  int64_t today = day(now);
  return openedDay >= 0 && today >= 0 && openedDay != today;
}
inline bool emptyLog(const char* name, bool directory, uint64_t size) {
  return !directory && size == 0 && LoggerFormat::validLogName(name);
}
inline bool expiredLog(const char* name, bool directory, bool active, int64_t modified, int64_t now) {
  int64_t modifiedDay = day(modified), today = day(now);
  return !directory && !active && LoggerFormat::validLogName(name) &&
    modifiedDay >= 0 && today >= 0 && modifiedDay <= today - 30;
}
inline bool exists(const std::string& path) { struct stat s; return stat(path.c_str(), &s) == 0; }
inline bool presence(const std::string& path, bool& present) {
  struct stat s;
  present = stat(path.c_str(), &s) == 0;
  return present || errno == ENOENT;
}
inline bool durable(FILE* f) {
  if (fflush(f)) return false;
#ifdef _WIN32
  return _commit(_fileno(f)) == 0;
#else
  return fsync(fileno(f)) == 0;
#endif
}
inline bool copy(FILE* in, FILE* out, uint64_t bytes) {
  char buffer[1024];
  while (bytes) {
    size_t n = bytes < sizeof(buffer) ? size_t(bytes) : sizeof(buffer);
    if (fread(buffer, 1, n, in) != n || fwrite(buffer, 1, n, out) != n) return false;
    bytes -= n;
    cooperate();
  }
  return true;
}
inline bool number(const char* field, size_t width, uint64_t& value) {
  value = 0;
  size_t i = 0;
  for (; i < width && field[i] >= '0' && field[i] <= '7'; ++i) value = value * 8 + field[i] - '0';
  if (!i) return false;
  for (; i < width; ++i) if (field[i] && field[i] != ' ') return false;
  return true;
}
// Copy and validate an existing TAR, omitting only its two end blocks.
// When looking up a member, compare its bytes before allowing source deletion.
inline bool scan(FILE* in, FILE* out, const char* name = nullptr, FILE* source = nullptr, bool* found = nullptr) {
  char block[512];
  for (;;) {
    if (fread(block, 1, sizeof(block), in) != sizeof(block)) return false;
    bool zero = true;
    for (char c : block) if (c) zero = false;
    if (zero) {
      if (fread(block, 1, sizeof(block), in) != sizeof(block)) return false;
      for (char c : block) if (c) return false;
      return true;
    }
    uint64_t size, checksum;
    if (!memchr(block, 0, 100) || !LoggerFormat::validName(block) || block[156] != '0' ||
        !number(block + 124, 12, size) || !number(block + 148, 7, checksum)) return false;
    unsigned sum = 0;
    for (unsigned i = 0; i < 512; ++i) sum += i >= 148 && i < 156 ? ' ' : static_cast<unsigned char>(block[i]);
    if (checksum != sum) return false;
    if (out && fwrite(block, 1, 512, out) != 512) return false;
    bool match = name && !strcmp(block, name);
    if (match) {
      struct stat s;
      if (fstat(fileno(source), &s) || uint64_t(s.st_size) != size) return false;
      rewind(source);
    }
    uint64_t remaining = size + ArchiveFormat::padding(size);
    uint64_t content = size;
    while (remaining) {
      char data[1024], comparison[1024];
      size_t n = remaining < sizeof(data) ? size_t(remaining) : sizeof(data);
      if (fread(data, 1, n, in) != n || (out && fwrite(data, 1, n, out) != n)) return false;
      size_t compare = content < n ? size_t(content) : n;
      if (match && (fread(comparison, 1, compare, source) != compare || memcmp(data, comparison, compare))) return false;
      content -= compare; remaining -= n;
      cooperate();
    }
    if (match && found) *found = true;
  }
}
inline bool recover(const std::string& archive) {
  const std::string backup = archive + ".bak";
  bool hasBackup, hasArchive;
  if (!presence(backup, hasBackup)) return false;
  if (!hasBackup) return true;
  if (!presence(archive, hasArchive)) return false;
  if (!hasArchive) return rename(backup.c_str(), archive.c_str()) == 0;
  return remove(backup.c_str()) == 0;
}
// Enumerate calls visit(name, absolutePath, closeUnixSeconds) for closed CSVs
// of ONE day. Repeated enumeration avoids keeping a directory in RAM.
// It must report directory/read errors and keep the source set locked until
// this call returns; only the final enumeration is allowed to delete sources.
template<class Enumerate>
bool create(const std::string& archive, Enumerate enumerate) {
  if (!recover(archive)) return false;
  const std::string temporary = archive + ".tmp", backup = archive + ".bak";
  bool hadArchive;
  if (!presence(archive, hadArchive)) return false;
  FILE* out = fopen(temporary.c_str(), "wb");
  if (!out) return false;
  bool ok = true;
  if (hadArchive) {
    FILE* old = fopen(archive.c_str(), "rb");
    ok = old && scan(old, out);
    if (old) fclose(old);
  }
  if (ok) ok = enumerate([&](const char* name, const std::string& path, int64_t modified) {
    FILE* source = fopen(path.c_str(), "rb");
    if (!source) return false;
    bool found = false, good = true;
    if (hadArchive) {
      FILE* old = fopen(archive.c_str(), "rb");
      good = old && scan(old, nullptr, name, source, &found);
      if (old) fclose(old);
    }
    if (good && !found) {
      struct stat s; char header[512];
      good = !fstat(fileno(source), &s) && s.st_size >= 0 &&
        ArchiveFormat::header(header, name, uint64_t(s.st_size), uint64_t(modified));
      rewind(source);
      if (good) good = fwrite(header, 1, 512, out) == 512 && copy(source, out, uint64_t(s.st_size));
      char zeros[512] = {};
      size_t padding = good ? ArchiveFormat::padding(uint64_t(s.st_size)) : 0;
      if (good) good = fwrite(zeros, 1, padding, out) == padding;
    }
    fclose(source); return good;
  });
  char end[1024] = {};
  if (ok) ok = fwrite(end, 1, sizeof(end), out) == sizeof(end) && durable(out);
  if (fclose(out)) ok = false;
  if (!ok) { remove(temporary.c_str()); return false; }
  if (hadArchive && rename(archive.c_str(), backup.c_str())) return false;
  if (rename(temporary.c_str(), archive.c_str())) { recover(archive); return false; }
  // Only a completely written, synced and published archive permits deletion.
  ok = enumerate([&](const char*, const std::string& path, int64_t) { return remove(path.c_str()) == 0; });
  if (hadArchive) remove(backup.c_str());
  return ok;
}
}
