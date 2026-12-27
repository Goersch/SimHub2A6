#pragma once
#include "ResourceStats.h"

namespace SystemUsage {
bool begin();
ResourceStats::Snapshot snapshot();
}
