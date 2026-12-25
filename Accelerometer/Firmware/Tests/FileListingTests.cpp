#include "../Accelerometer/FileListing.h"
#include <assert.h>
#include <stdio.h>

int main() {
  using namespace FileListing;
  assert(dateKey("2026-12-25_12-30-45_s1_0.csv", 1700000000) == 20261225123045ULL);
  assert(dateKey("2026-12-25_12-30-45.csv", 0) == 20261225123045ULL);
  assert(dateKey("boot_ab123456_1234.log", 1700000000) == 20231114221320ULL);
  assert(dateKey("legacy.csv", 1700000000) == 20231114221320ULL);
  assert(dateKey("unsynced_1234.csv", 1700000000) == 0);
  assert(dateKey("boot_unknown.log", 0) == 0);
  Entry mixed[] = {
    {"unsynced_test.csv", 10, 0, 0},
    {"2026-12-25_12-30-45_s1_0.csv", 10, 20261225123045ULL, 0},
    {"legacy.csv", 10, 20231114221320ULL, 1700000000},
    {"2026-12-25_12-30-45_s2_0.csv", 10, 20261225123045ULL, 0}
  };
  sort(mixed, 4);
  assert(!strcmp(mixed[0].name, "2026-12-25_12-30-45_s2_0.csv"));
  assert(!strcmp(mixed[1].name, "2026-12-25_12-30-45_s1_0.csv"));
  assert(!strcmp(mixed[2].name, "legacy.csv"));
  assert(!strcmp(mixed[3].name, "unsynced_test.csv"));
  // Both folders must be sorted globally before their 32-entry pages are sliced.
  for (const char* extension : {"csv", "log"}) {
    Entry entries[70] = {};
    for (unsigned i = 0; i < 70; ++i) {
      snprintf(entries[i].name, sizeof(entries[i].name), "file_%u.%s", i, extension);
      entries[i].modified = 1700000000 + i;
      entries[i].date = dateKey(entries[i].name, entries[i].modified);
    }
    sort(entries, 70);
    for (unsigned i = 0; i < 70; ++i) assert(entries[i].modified == 1700000069 - i);
    assert(entries[31].modified > entries[32].modified);
    assert(entries[63].modified > entries[64].modified);
  }
  sort(nullptr, 0);
  puts("File listing tests passed");
}
