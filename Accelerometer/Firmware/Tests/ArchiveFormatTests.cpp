#include "../Accelerometer/ArchiveFormat.h"
#include <assert.h>
#include <string>
#include <vector>

int main(int argc, char** argv) {
  char names[ArchiveFormat::MaxFiles][ArchiveFormat::NameSize];
  auto parse = [&](const std::string& value) { return ArchiveFormat::selection(value.data(), value.size(), names); };
  assert(parse("files=a.csv,b.csv\r\n") == 2);
  assert(std::string(names[0]) == "a.csv" && std::string(names[1]) == "b.csv");
  assert(parse("files=boot_ab123456_1234.log,boot_cd789012_5678.log") == 2);
  for (const char* body : {"files=", "files=\r\n", "files=a.csv,", "files=a.csv,,b.csv", "files=a.csv,a.csv",
       "files=../a.csv", "files=/a.csv", "files=a.csv\r\nfiles=b.csv\r\n", "files=a%2fc.csv", "other=a.csv"}) assert(!parse(body));
  assert(!parse(std::string("files=a.csv\0b.csv", 17)));
  std::string maximum = "files=";
  for (unsigned i = 0; i < ArchiveFormat::MaxFiles; ++i) { if (i) maximum += ','; maximum += "file_" + std::to_string(i) + ".csv"; }
  assert(parse(maximum) == ArchiveFormat::MaxFiles);
  assert(!parse(maximum + ",overflow.csv"));
  assert(parse("files=" + std::string(91, 'a') + ".csv") == 1);
  assert(!parse("files=" + std::string(92, 'a') + ".csv"));
  char block[ArchiveFormat::BlockSize];
  assert(ArchiveFormat::header(block, "test.csv", (1ULL << 33) - 1, 0));
  assert(!ArchiveFormat::header(block, "test.csv", 1ULL << 33, 0));
  assert(!ArchiveFormat::header(block, "../test.csv", 1, 0));
  for (uint64_t size : {0ULL, 1ULL, 511ULL, 512ULL, 513ULL, 2147483648ULL})
    assert((size + ArchiveFormat::padding(size)) % 512 == 0 && ArchiveFormat::padding(size) < 512);
  if (argc == 2) {
    FILE* file = nullptr;
    assert(!fopen_s(&file, argv[1], "wb") && file);
    const unsigned sizes[] = {0, 1, 511, 512, 513};
    for (unsigned size : sizes) {
      std::string name = "size_" + std::to_string(size) + ".csv";
      assert(ArchiveFormat::header(block, name.c_str(), size, 1700000000));
      assert(fwrite(block, 1, sizeof(block), file) == sizeof(block));
      std::vector<char> data(size, 'A');
      assert(fwrite(data.data(), 1, size, file) == size);
      memset(block, 0, sizeof(block));
      size_t padding = ArchiveFormat::padding(size);
      assert(fwrite(block, 1, padding, file) == padding);
    }
    memset(block, 0, sizeof(block));
    assert(fwrite(block, 1, sizeof(block), file) == sizeof(block));
    assert(fwrite(block, 1, sizeof(block), file) == sizeof(block));
    assert(!fclose(file));
  }
  puts("Archive format tests passed");
}
