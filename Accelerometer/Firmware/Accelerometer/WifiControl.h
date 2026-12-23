#pragma once
#include <Arduino.h>

namespace WifiControl {
// Radio operations belong to the network task. HTTP calls only queue changes.
void begin();
bool start();
void stop();
void tick();
bool resetRequested();
String status();
String networks();
const char* scan();
const char* configure(bool client, const String& ssid, const String& password);
}
