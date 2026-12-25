#pragma once
#include "LoggerFormat.h"

namespace ArchiveFormat {
constexpr unsigned MaxFiles = 32;
constexpr size_t NameSize = 96, BlockSize = 512;
// Native HTML text/plain forms avoid buffering an archive in browser memory.
inline unsigned selection(const char* body, size_t length, char names[MaxFiles][NameSize]) {
  if (length < 6 || memcmp(body, "files=", 6)) return 0;
  if (length >= 2 && body[length - 2] == '\r' && body[length - 1] == '\n') length -= 2;
  unsigned count = 0;
  for (size_t start = 6; start < length;) {
    size_t end = start;
    while (end < length && body[end] != ',') ++end;
    size_t n = end - start;
    if (!n || n >= NameSize || count == MaxFiles || memchr(body + start, 0, n)) return 0;
    memcpy(names[count], body + start, n); names[count][n] = 0;
    if (!LoggerFormat::validRecordingName(names[count]) && !LoggerFormat::validLogName(names[count])) return 0;
    for (unsigned i = 0; i < count; ++i) if (!strcmp(names[i], names[count])) return 0;
    ++count;
    if (end == length) break;
    start = end + 1;
    if (start == length) return 0;
  }
  return count;
}
inline bool octal(char* field, size_t width, uint64_t value) {
  memset(field, '0', width - 1); field[width - 1] = 0;
  for (size_t i = width - 1; i && value; value >>= 3) field[--i] = char('0' + (value & 7));
  return value == 0;
}
inline bool header(char out[BlockSize], const char* name, uint64_t size, uint64_t modified) {
  if (!LoggerFormat::validRecordingName(name) && !LoggerFormat::validLogName(name)) return false;
  memset(out, 0, BlockSize); memcpy(out, name, strlen(name));
  octal(out + 100, 8, 0644); octal(out + 108, 8, 0); octal(out + 116, 8, 0);
  if (!octal(out + 124, 12, size) || !octal(out + 136, 12, modified)) return false;
  memset(out + 148, ' ', 8); out[156] = '0';
  memcpy(out + 257, "ustar", 5); memcpy(out + 263, "00", 2);
  unsigned sum = 0;
  for (size_t i = 0; i < BlockSize; ++i) sum += static_cast<unsigned char>(out[i]);
  octal(out + 148, 7, sum); out[155] = ' ';
  return true;
}
inline size_t padding(uint64_t size) { return size_t((BlockSize - size % BlockSize) % BlockSize); }
}
