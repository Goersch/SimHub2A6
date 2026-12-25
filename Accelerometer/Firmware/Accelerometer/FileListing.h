#pragma once
#include <algorithm>
#include <stdint.h>
#include <stdio.h>
#include <string.h>
#include <time.h>

namespace FileListing {
struct Entry {
  char name[96];
  uint64_t size, date;
  int64_t modified;
};
// Match the date displayed by the web UI, independent of the local time zone.
inline uint64_t dateKey(const char* name, int64_t modified) {
  if (!strncmp(name, "unsynced_", 9)) return 0;
  const size_t length = strlen(name);
  if (length == 14 && !strcmp(name + 10, ".tar") && name[4] == '-' && name[7] == '-') {
    uint64_t key = 0;
    for (unsigned i = 0; i < 10; ++i) {
      if (i == 4 || i == 7) continue;
      if (name[i] < '0' || name[i] > '9') return 0;
      key = key * 10 + unsigned(name[i] - '0');
    }
    return key * 1000000;
  }
  if (length >= 23 && !strcmp(name + length - 4, ".csv") &&
      name[4] == '-' && name[7] == '-' && name[10] == '_' &&
      name[13] == '-' && name[16] == '-' && (name[19] == '_' || name[19] == '.')) {
    uint64_t key = 0;
    bool valid = true;
    for (unsigned i = 0; i < 19; ++i) {
      if (i == 4 || i == 7 || i == 10 || i == 13 || i == 16) continue;
      if (name[i] < '0' || name[i] > '9') { valid = false; break; }
      key = key * 10 + unsigned(name[i] - '0');
    }
    if (valid) return key;
  }
  if (modified <= 0) return 0;
  time_t seconds = time_t(modified);
  tm utc = {};
  if (!gmtime_r(&seconds, &utc)) return 0;
  uint64_t key = unsigned(utc.tm_year + 1900);
  for (int field : {utc.tm_mon + 1, utc.tm_mday, utc.tm_hour, utc.tm_min, utc.tm_sec})
    key = key * 100 + unsigned(field);
  return key;
}
inline bool newerFirst(const Entry& left, const Entry& right) {
  if (left.date != right.date) return left.date > right.date;
  return strcmp(left.name, right.name) > 0;
}
inline void sort(Entry* entries, size_t count) {
  if (count > 1) std::sort(entries, entries + count, newerFirst);
}
}
