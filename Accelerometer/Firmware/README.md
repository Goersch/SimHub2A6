# Standalone ESP32-S3 Data Logger

The firmware extends the existing **ESP32-S3 DevKitC-1 N16R8** profile
(16 MB Quad Flash, 8 MB Octal PSRAM). The four ADXL346 sensors remain at 800 Hz,
full resolution and ±16 g, with the existing interrupts and OR-gate circuit.
ADXL345 devices are also accepted. USB framing version 1 is retained;
acquisition profile 4 requires the updated C# application.

## Connecting the microSD card

Use a **3.3 V-compatible SPI microSD module**; do not use 5 V signals.
Check the actual module wiring and any additional loads on the board before
connecting it. A stable 3.3 V supply, common ground, and short wires are
particularly important when Wi-Fi is active at the same time.

| microSD module | ESP32-S3 | `[sd]` setting |
| --- | --- | --- |
| VCC | 3V3 | — |
| GND | GND | — |
| CLK / SCK | GPIO 2 | `sck` |
| DI / MOSI | GPIO 42 | `mosi` |
| DO / MISO | GPIO 1 | `miso` |
| CS | GPIO 41, direct | `cs` |

The SD card uses **HSPI**; the sensors share one **FSPI** controller with
separate SCK pins **46/3/38/12** (channels 1/2/3/4 = VL/VR/HL/HR),
shared MISO 13, and MOSI 11. Before asserting CS, the firmware routes FSPI's
clock through the GPIO matrix to that sensor only. Other SCK pins idle HIGH
(SPI mode 3); do not connect the four SCK wires together.
Sensor CS pins (VL/VR/HL/HR): 8/7/16/4;
INT1 pins (VL/VR/HL/HR): 10/9/21/47. SD-CS does not pass through an OR gate.
SD-SPI normally runs at 9 MHz for data transfers. The Arduino SD library
initializes the card at 400 kHz. Detection resets the card and SPI bus before
each attempt, checks SPI initialization, and retries at 4 MHz and 1 MHz if
needed. The status page reports the attempt count, selected clock, failed
step and FatFs result. Filesystem validation, a sector read and the recordings
folder check must also succeed; the firmware never formats a card.
A lower clock can help diagnose communication trouble but does not guarantee
sufficient recording throughput at 800 Hz, especially with output interval 1.
The sensor rate does not change the SD SPI clock or its separate controller.

On the **ESP32-S3**, GPIO46 is output-capable. GPIO46 and GPIO3 are strapping
pins, sampled during reset: sensor inputs must leave them high impedance at
that time. Do not add a SCK pull-up to GPIO46: download boot requires GPIO46
LOW with GPIO0 LOW. GPIO3 can select the JTAG source depending on the eFuses.
Firmware drives these clocks only after boot. GPIO38 and GPIO12 are available
on this N16R8 profile; GPIO33–37 remain reserved for Octal PSRAM, and GPIO19/20
remain available for native USB. See the
[ESP32-S3 datasheet, pin definitions and boot configurations](https://documentation.espressif.com/esp32_s3_datasheet_en.pdf).
The [DevKitC-1 v1.1](https://docs.espressif.com/projects/esp-dev-kits/en/latest/esp32s3/esp32-s3-devkitc-1/user_guide_v1.1.html)
also connects the RGB LED input to GPIO38 (the original revision uses GPIO48).
On v1.1 the LED may react to sensor clocks; do not run LED routines that
reconfigure GPIO38 while it is used as sensor SCK.

All four SD GPIO pins and the clock are defined in
[BoardConfig.h](Accelerometer/BoardConfig.h). These are **build settings**,
not a file on the SD card. Recompile and upload after changing them. Other
board variants require a verified board profile; their wiring is not detected
automatically.

Use **FAT32**; testing with a card of at least 32 GB is recommended. FAT12,
FAT16, and exFAT are rejected; the firmware does not format cards. By default,
the firmware uses no additional FAT partitions, so the check uses FatFs drive
`0:`. If additional FAT volumes are mounted later, this mapping must be
adjusted. Insert cards before startup, or mount one while recording is stopped
using “Detect SD card again”. This action is disabled during recordings and
downloads. Do not remove a card while it is being written.

## Building and starting

The firmware uses only components included with the installed
**Arduino-ESP32 3.3.12**: WiFi, DNSServer, SPI, SD/FatFs, and the ESP-IDF
HTTP server with asynchronous downloads. No additional Arduino libraries are
required. Verified with Arduino CLI 1.5.1.

The large recording and runtime-log queues are stored in PSRAM on the N16R8
profile. This leaves internal RAM available for Wi-Fi and the web server;
PSRAM must be enabled when compiling as shown below.

From the repository root:

Before the first firmware build, copy the empty template
`Accelerometer/Firmware/Accelerometer/WifiSecrets.example.h` to
`Accelerometer/Firmware/Accelerometer/WifiSecrets.h`. In the local file, set
`WIFI_AP_PASSWORD` to a custom password of 8–63 bytes. A missing file or an
empty, too-long, or too-short password prevents compilation; there is no
built-in fallback password. Changes to this file take effect on the ESP only
after rebuilding and uploading the firmware.

`.gitignore` excludes `WifiSecrets.h` from normal commits and pushes. Only the
empty template belongs in the repository. The local file contains plaintext
and must not be shared separately or added with `git add -f`. Compiled
firmware and build outputs may also contain the password, so the standard
build directories are ignored as well. If you use other build paths, make
sure they are excluded too. This prevents accidental publication; it does not
prevent someone from extracting the password from firmware on the device.
Passwords published previously remain in Git history and should be replaced.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File Accelerometer/Firmware/build.ps1
```

Alternative CLI path: `-Cli C:/Path/arduino-cli.exe`. The build script
generates `WebAssets.generated.h` from WebUi.html and **`INI/Language.ini`,
section `[AccelerometerWeb]`**. This generated file is checked in for direct
Arduino IDE builds. After configuration or language changes, run this before
a direct CLI/IDE build:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File Accelerometer/Firmware/Prepare-Firmware.ps1
```

`-Check` verifies that generated files are up to date without changing them.
The C# **Tools / Firmware** feature runs the generator automatically before
compiling. The existing profile is:

```text
esp32:esp32:esp32s3:FlashSize=16M,FlashMode=qio,PSRAM=opi,PartitionScheme=app3M_fat9M_16MB,CDCOnBoot=cdc,USBMode=hwcdc
```

For a USB/UART adapter, use `CDCOnBoot=default`. Building alone does not
upload the firmware. Upload as before through the C# application or explicitly
with `arduino-cli upload --fqbn ... --port COM... --input-dir ...`.

After powering on, connect to the **Accelerometer** Wi-Fi network and use the
password set locally in `WifiSecrets.h`.
DHCP assigns addresses on `192.168.4.0/24`; up to four Wi-Fi clients can be
connected. The web interface is at **http://192.168.4.1/**. No router, PC,
Internet connection, NTP, or external RTC is required.

The home page opens directly to the control buttons and measurement charts.
“Status and information” opens `/status`, which shows the title, browser hint,
ESP32 system time, SD/recording status, and loss counters. “Back to
measurements” returns to the measurement page. Changing pages does not
interrupt an SD recording.
The status page's “Detect Accelerometer” button rescans all four sensor ports
and reinitializes detected sensors. Detection is unavailable during recording
or an SD-card operation.

### Wi-Fi mode and recovery

On “Status and information”, select **Access Point** or **Client**. For Client,
use **Scan networks**, choose an available 2.4 GHz SSID, enter its password,
and select **Connect**. Leave the password empty for an open network; otherwise
enter 8–63 bytes. Re-enter the password for each new connection attempt; the
stored password is never returned to the browser. Scans are asynchronous and
the acquisition task continues throughout connection attempts.

The AP remains available while connecting. A connection has 20 seconds to
complete, including DHCP. On success, the page displays the assigned client IP;
the AP closes 10 seconds later. Join the same network and open that IP in a
browser. If the attempt fails, or a connected client loses its connection,
the ESP restores AP mode, persists that mode, and shows a red error on the
status page. Rejoin **Accelerometer** and open `http://192.168.4.1/status` to
read it. Errors remain visible until the next configuration change (or reset).

Mode, SSID and password are stored atomically in the ESP32's NVS settings,
independently of the SD card, and loaded at startup. The password uses
AES-256-GCM with a fresh random nonce for every save and a random per-device
key. Version, mode and SSID are authenticated with the password. The driver
uses RAM credential storage, so it does not save another plaintext copy in
NVS. The key is stored on the device; this is application-level encryption,
not protection against extraction of the complete device flash. Settings are
sent in a same-origin HTTP POST body and are never included in a URL or log.

Press **BOOT** (GPIO 0) for at least 50 ms, then release it. The firmware saves
AP mode, finishes an active recording, flushes the runtime log and restarts.
It waits for release before resetting because GPIO 0 held low at reset selects
the ESP32 ROM download mode. The stored SSID and encrypted password are retained
when selecting AP or recovering with BOOT. The AP password remains the local
build setting from `WifiSecrets.h`. If NVS cannot save the recovery mode, the
firmware reports a storage error and does not reset. BOOT recovery also works
while USB has priority; USB priority still controls radio availability after
the restart.

Wildcard DNS and HTTP redirects handle the usual
`hotspot-detect.html`-, `generate_204`-, and `connecttest`/`ncsi` probes, as
well as unknown HTTP paths. Whether the page opens automatically depends on
the client. Keep the connection when prompted that Wi-Fi has no Internet
access. HTTPS addresses cannot be transparently redirected. To open the page
outside the Wi-Fi sign-in window, enter the
IP address manually in a browser. All HTML, CSS, JavaScript, and language
resources are stored in flash.

The four charts are named Port 1 through Port 4 and show X/Y/Z in m/s².
Automatic or symmetric manual Y-axis scaling and windows of
1/5/10/30/60 seconds can be selected. Pausing freezes the display; acquisition
and recording continue. The live-display pause button is disabled when no
sensor is detected. Live transmission has its own ring
buffer of 8,192 sensor samples in PSRAM (1,024 without PSRAM); a slow
browser may miss live points. These
transmission gaps are shown separately and do not affect SD recording. Up to
two downloads can run in parallel. The file list is limited to 32 entries per
page.

When the page opens, the ESP adopts the client time using `Date.now()` and
`settimeofday()` if it has not yet been synchronized. The time button can
correct it later. UTC is used internally; the display uses the client's local
time zone. A clear notice is shown before time synchronization.
The web display uses only the latest time value reported by the ESP and does
not continue advancing it in the browser. If a status request fails or no
new time value arrives for more than three seconds, a notice indicates that
the ESP time is unavailable.
File names use UTC. Monotonic microseconds from `esp_timer_get_time()` are
unaffected by calendar-time corrections. The display does not guarantee
physical accuracy to one microsecond.

## Status CPU and memory

The top of Status and Information shows CPU load for Core 0 and Core 1, used
internal RAM, and used PSRAM, each as a percentage and a progress bar. A low
priority task samples once per second; the existing status request reads the
cached result without scanning all tasks or delaying sensor acquisition.
CPU load is `100 * (1 - delta_idle_us / delta_elapsed_us)` separately per core.
It uses the SDK's FreeRTOS idle runtime counters with the ESP timer time base,
and handles 32-bit idle-counter rollover. The initial CPU baseline, unsupported
SDK runtime-statistics configurations and stale readings are shown unavailable.

RAM uses `MALLOC_CAP_INTERNAL | MALLOC_CAP_8BIT`; PSRAM uses
`MALLOC_CAP_SPIRAM | MALLOC_CAP_8BIT`. Percent used is `(total-free)/total` for
each allocatable heap. Static allocations and memory outside those heaps are
excluded, as explained in the page hint. Missing PSRAM is unavailable rather
than displayed as zero used. Showing the heaps separately keeps the internal
memory reserve visible.

`/api/status` includes `system.sample_age_ms`, `system.cpu_load_pct` (two values),
`system.ram_used_pct`, and `system.psram_used_pct`, including during SD detection.
Individual unavailable percentages are JSON null. The page refreshes roughly
once per second without overlapping requests and expires values after 2.5 s;
network failures clear the displayed values instead of preserving stale loads.
The card is present only on the status page, with a responsive layout and
localized labels, units, unavailable states and accessible bar descriptions.

## Web live data

The web live history holds 8,192 samples in PSRAM, about 2.56 seconds at four
sensors and 800 Hz, with a 1,024-entry internal-RAM fallback. This history is
independent of the USB output queue and SD recording interval. The former
512-entry history retained only 160 ms, less than a browser poll plus its
response/drawing time, which caused periodic blank regions on every chart.

The measurement page requests `/api/live?after=<cursor>&format=bin`. Each
response contains at most 1,024 records of 40 bytes and a 24-byte `ACWL` header.
It preserves ESP timestamps, dynamic acceleration and inclination as their
original values; binary float32 avoids JSON float formatting and reduces
network/CPU load. `next` advances only over that response's page; `more` causes
an immediate follow-up request instead of the normal 100 ms delay. No sample
values are interpolated to conceal missing data. Real history overruns, sensor
FIFO flags and time gaps remain visible.

The browser retains a complete 60-second history at 800 Hz per sensor. Drawing
reduces each pixel bucket to its original first/minimum/maximum/last points in
time order, preserving peaks and segment boundaries without issuing hundreds
of thousands of canvas commands. Both dynamic and angle modes share this path.
Malformed live payloads produce the localized `live_invalid` diagnostic.

Without `format=bin`, the endpoint still returns JSON arrays with their original
fields, plus `more`; JSON clients should follow `next` until `more` is false.
The binary header is little-endian: magic `ACWL` (4 bytes), version:u16 (=1),
recordBytes:u16 (=40), bootId:u32, next:u32, count:u16, sampleRate:u16,
flags:u32 (bit 0 history gap, bit 1 more pages). Each record contains sequence:u32,
sensor:u8, flags:u8, reserved:u16 (=0), espUs:u64, dynamicXYZ:3*f32,
inclinationXYZ:3*f32. Header/record lengths, rates, flags, sensor IDs, finite
values and safe browser timestamps are validated before the cursor advances.

## USB priority

USB records use acquisition profile 4: original Int16 X/Y/Z counts, dynamic
X/Y/Z float32 values, and X/Y/Z float32 angles. A block shares absolute ESP/UTC
anchors and records signed microsecond deltas. This reduces each record from
58 to 40 bytes without discarding raw information or quantizing derived values.
The host performs the same nominal raw-count conversion as the firmware.
Use matching firmware and C# builds; previous acquisition profiles are rejected.

The output queue prefers 8,192 entries in PSRAM, covering about 2.56 seconds at
four sensors, 800 Hz and interval 1. If PSRAM allocation fails it falls back to
1,024 entries in internal RAM; the chosen memory and capacity are reported.
A once-per-second diagnostic packet reports occupancy, peak, send duration,
actual TX rates and incomplete frames. C# adds measured RX rates and displays
these values with the link type and configured interval. Native USB CDC is the
preferred connection for full 800 Hz output. UART at 921,600 baud requires a
reduced output rate; interval 3 is about 44.2 kB/s, while interval 1 is about
132.5 kB/s and exceeds the UART limit. The UI warns about that configuration.


After startup, the Wi-Fi task waits 2.5 seconds so the C# application can
complete the USB handshake before the radio is enabled.
A valid protocol request from the existing C# application activates USB
priority: an SD recording is stopped cleanly, downloads are aborted, and
HTTP, DNS, and the Wi-Fi AP are shut down. Existing USB acquisition continues.
A USB power cable or serial terminal alone does not disable Wi-Fi.
When no SD recording is active, time synchronization no longer triggers an
SD close or a storage query; SD card probes are paused while USB has priority.

If the serial output reports `Brownout detector was triggered`, the ESP has
detected a supply-voltage drop. Check the USB cable, power supply, and SD
module supply. The startup delay is not a substitute for a stable supply; the
brownout detector remains enabled.

A regular C# disconnect sends `Stop` and immediately restores the selected
Wi-Fi mode. If the application exits abruptly or is unplugged without sending
`Stop`, the last USB time anchor plus ten seconds is used as the timeout:
with the default PC settings, about 100 seconds after the last time
synchronization, or at most 910 seconds with the longest configured lease.
During a download, shutdown may take up to the two-second socket timeout
longer. An earlier SD recording does not restart automatically when Wi-Fi
returns.

## CSV and error handling

Recordings require at least one detected sensor on any port. The sensors
detected when recording starts are fixed for that recording. If one of them
fails, the recording is stopped cleanly; a new recording can then be started
with the remaining sensors.
Measurement acquisition and the web interface also work without an SD card.
In that case, chart display settings use the firmware defaults; changes to
those settings cannot be saved without a card. Wi-Fi settings use internal
NVS storage and remain available without a card.
The reason recording cannot start is shown directly below the controls.
File management opens as a separate `/files` page and explicitly shows an
empty file list or loading errors. “Back” returns to the measurement page.
Changing pages does not interrupt a recording; the file page does not request
live measurements.

At every ESP startup, a separate, uniquely named runtime log is created on
the SD card under `/logs/`. After time synchronization, the writer checks the
UTC date once per second and opens a new log at every date change, including
during recordings/downloads. Initial synchronization assigns the existing boot
log to the current day. Queued entries are drained to the old log before it is
flushed and closed; new entries then go to the new log. Existing logs are never
overwritten. If creating the new log fails, the current one stays open and the
writer retries. It contains only important events such as boot,
card status, sensor detection, time synchronization, recording start/stop,
and errors; individual measurements are not logged. Entries are queued and
written by the SD task without servicing the measurement-sample queue.
In the file manager, use “Folder” to switch between measurement recordings
and “Runtime logs”. Individual and group downloads and deletion work for
both folders; the currently active log file is protected.
On SD mount (including startup), empty `.log` files are deleted before the
new runtime log is opened. After time synchronization, closed logs with a FAT
modification date on or before today minus 30 calendar days (UTC) are deleted
automatically. Cleanup runs once per UTC day, including after startup or SD
remount, with a check once a minute; recordings and downloads defer cleanup. The active
runtime log, directories, and logs without a reliable date are protected.
Failed deletions are retried on the next check. Logs can also be deleted in
the file manager; there is no automatic size limit.

Closed CSVs from previous UTC days are moved into `/recordings/YYYY-MM-DD.tar`,
using the file's last modification time, explicitly set when it closes (also
for size-split parts). The archive date is the closing day, not the start date
in the CSV name. Checks run once a minute after time synchronization, including
after restart, and catch up older days. Archiving waits until recording and
downloads are stopped; it never splits an active recording at midnight.
Files closed without a synchronized clock retain an unknown date and are not
automatically archived. For existing files, their FAT modification date is used.
Archives appear in the recording file manager and support download/deletion.
TAR is uncompressed. Creation uses a temporary file and a recoverable backup
when extending an existing daily archive, so temporary free space is required.
CSV sources are deleted only after the completed archive is synced and published.
After interruption, existing members are compared byte for byte before duplicate
sources are removed. Write errors leave the source CSVs available for retry.
FAT32's single-file limit (less than 4 GiB) also applies to daily archives;
if a day's CSVs exceed it, they remain as individual files.
Web settings for the time range, automatic/manual Y-axis, chart type
(acceleration or inclination angles), X/Y/Z channels, gravity filter
cutoff, and recording interval are stored in `/settings.ini` on the SD card in
the `[Web]` section.
The Status and Information page accepts a gravity low-pass cutoff of 1–399 Hz,
initially 1 Hz. Each axis uses a first-order filter with
`alpha = 1 - exp(-2*pi*cutoff_hz*actual_dt_seconds)`. The actual interval comes
from consecutive acquisition timestamps, separately for each sensor. FIFO
backfilled timestamps remain estimates and keep their existing flags.
The first 800 samples per sensor (one second at 800 Hz) initialize the gravity
vector with their mean. Keep all sensors stationary during this startup phase,
also after sensor detection. No measurement records are emitted until a sensor
is initialized. Subsequent filter changes preserve its estimate.
Dynamic acceleration is `raw - estimated_gravity`; inclination uses the gravity
vector. Resting sensors therefore converge to zero dynamic acceleration at any
orientation, including inverted poses. Raw data is never modified. The sensors
have no gyroscope: slow/sustained acceleration can be interpreted as gravity,
so this does not physically separate tilt and translation in all situations.

The page displays the 1.25 ms acquisition period and allows recording/output
every 1–1000th sample (new settings default to 3; saved intervals are retained). This decimates both SD and USB; filter processing and
web live data remain at 800 Hz. Filter and interval settings cannot be changed
during recording. SD settings now use `gravity_filter_hz`; the old Butterworth
`filter_hz` setting is ignored so an existing card starts with the new 1 Hz
default. The HTTP setting name remains `filter_hz`. Valid new settings survive
restart, while other SD settings retain their values.
The angle view shows current gravity-derived axis inclinations in degrees;
the acceleration view shows dynamic acceleration in m/s².
The firmware web interface is entirely in English, including status, errors,
and confirmations. “Detect Accelerometer” and “Detect SD card again” are on the status page.
“Take Over Browser Time” is also on the status page. The measurement page
shows the current ESP32 system time in the local time zone directly above
the controls; before time synchronization it shows “Time not synchronized”.

CSV and LOG files are sorted by the displayed date, newest first, across all
pages. Files without a known date appear last; equal dates use descending file
names for a stable order.
Checkboxes next to file names select files.
“Select files on this page” selects all available files on the current page
(up to 32). The selection is cleared when refreshing or changing pages.
“Delete selected” displays the specific file list for confirmation once,
then reports successes and failures. Active recording files cannot be
selected.
“Download selected” returns the selection as an uncompressed TAR archive for
the selected folder (`recordings.tar` or `logs.tar`).
The archive is streamed directly from the ESP in 4 KiB blocks with constant
RAM usage; the browser does not need to buffer all recordings.
The TAR can be extracted on a PC with standard archive utilities.
During a download, the firmware protects the selected files from deletion
and prevents the card from being remounted. Network or read errors terminate
the transfer incompletely rather than falsely presenting a truncated
download as successful.

Files are stored under `/recordings/`, for example
`2026-12-14_19-30-00_s1_0.csv`. Without time synchronization, names contain
`unsynced`, a random boot identifier, and monotonic microseconds. Existing
files are never appended to or overwritten. A new file with its own header
is started before reaching 2 GiB.

The CSV comment header contains the magic value `ACC4_RAW_CSV_V6`, Unix start
time in microseconds (0 if not synchronized), synchronization status, boot
identifier, part number, sensor and axis counts, ordering, active sensor mask
(`active_sensor_mask`, bits 0 through 3 correspond to Ports 1 through 4),
sample rate, measurement range, scaling factors, units, angle formula, and
monotonic time origin. Numbers use a decimal point regardless of the client
locale.

Each data row begins with `date_utc` (`DD.MM.YYYY`) and `time_utc`
(`HH:MM:SS:fff`, three millisecond digits). Both columns are calculated from
the UTC start-time anchor and the timestamp of the first active port; they
remain empty without synchronization. They are followed by `relative_us`,
twelve original signed 16-bit raw values in Port1/Port2/Port3/Port4 and
X/Y/Z order, then twelve `*_dynamic_m_s2` columns, `*_us` and `*_flags` for each sensor, and cumulative loss
counters. Raw values are not rounded or reconstructed from USB
floats. Columns for all four ports are retained; values, timestamps, and
flags for missing sensors remain empty (`missing_sensor_values=empty`)
rather than containing fabricated zeroes.
Conversion: `raw × 0.0039 g` or `raw × 0.0039 × 9.80665 m/s²`.
The next twelve `*_angle_deg` columns contain the current gravity-derived
axis inclinations for each port in degrees. They are not Euler angles.
The final twelve `*_raw_m_s2` columns contain unmodified, scaled raw acceleration
in m/s², matching the first USB channel group. The dynamic and angle groups also
match the USB values. Original Int16 counts remain in the earlier raw columns
for later analysis. The CSV has 61 columns; missing ports have empty values in
all groups. All groups follow the same configured recording interval.

The web page switches its charts between dynamic acceleration in m/s² and
the current inclination angles in degrees.

The sensors run independently: each row combines the next sample from every
active sensor FIFO; it does **not** claim that the measurements are
simultaneous. For precise comparisons, use the individual `*_us` columns;
`relative_us` corresponds to the first active port in Port 1 through Port 4
order. Flag bit 1 marks FIFO overflow; bit 2 marks an estimated timestamp.
As before, timestamps are derived from Data-Ready/FIFO.

Acquisition runs on Core 1 at higher priority and does not wait for the
network or SD card. A bounded RAM buffer for 2,048 sensor samples (about
0.64 seconds at four sensors and interval 1) decouples the SD writer task on Core 0.
It groups samples across 64 additional FIFO slots and writes in 8 KiB blocks;
at least once per second, a partial block is also written and flushed.
SD file operations share a mutex; downloads read only 4 KiB at a time under
the lock and release it before sending data over the network.

`lost_samples` counts sensor samples not stored in complete CSV rows because
of full RAM/grouping buffers and incomplete groups at stop. The final comment
lines also contain stop losses.
`fifo_flagged_samples` counts samples marked with sensor FIFO overflow; the
exact number of samples previously lost in the ADXL is unknown due to
hardware limitations.
After an SD write error, the number of values actually not saved may be
greater than the buffer loss counter; the error is reported explicitly.

If the card is full or a write fails, recording stops. Card removal is
detected during writes or by an additional read probe every five seconds.
After changing the card, use the mount button. Downloads do not read an
entire file into RAM. Active recording files are blocked from download and
deletion; deletion is rejected during downloads. Before deleting, the
interface asks for confirmation on the page, both for individual files and
for a selection. It does not use a native browser dialog, so it also works in
Wi-Fi sign-in windows that suppress `confirm()`.
Only flat, validated CSV file names are accepted. HTTP controls are intended
for the local WPA2 AP network or a trusted client network.

A regular stop drains the RAM buffer, flushes, and closes the file.
A power failure can lose RAM/controller buffers and FAT metadata; a flush is
not protection against power loss. A stable power supply and orderly stop are
required for valuable measurements.

## Test instructions

Run software checks from the repository root:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File Accelerometer/build.ps1 -Test
powershell -NoProfile -ExecutionPolicy Bypass -File Accelerometer/Firmware/Prepare-Firmware.ps1 -Check
powershell -NoProfile -ExecutionPolicy Bypass -File Accelerometer/Firmware/Tests/Test-WifiControl.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File Accelerometer/Firmware/Tests/Test-SensorClock.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File Accelerometer/Firmware/Tests/Test-Filter.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File Accelerometer/Firmware/build.ps1
```

In a Visual Studio Developer Command Prompt, compile and run the native tests
with `/EHsc /std:c++14 /W4 /WX`: `Firmware/Tests/WireProtocolTests.cpp`,
`Firmware/Tests/LoggerFormatTests.cpp`, and `Firmware/Tests/FilterTests.cpp`.
`Firmware/Tests/ArchiveFormatTests.cpp`
also checks file selection, path validation, TAR headers, size limits, and
block boundaries. An optional argument is the path to a test archive with
file sizes 0, 1, 511, 512, and 513 bytes (each containing ASCII `A`), which
can be opened with an independent TAR utility.
The logger tests cover Int16 limits, raw and dynamic acceleration, inclination
angles, configurable sample decimation, missing sensors, individual timestamps, large monotonic time
jumps, buffer limits, loss-bearing sensor FIFO grouping, the 2 GiB limit,
and path validation. `Test-Filter.ps1` runs processing, logger, wire, web-history, and resource-statistics tests.
The processing tests cover stationary initialization, arbitrary sensor orientation,
irregular sampling intervals, filter changes, independent sensors, and preserved raw inputs.
Web-history tests cover 300 ms polling, two-second pauses, bounded catch-up pages,
real overruns, counter wrap, and a binary fixture shared with the browser tests.
Resource tests cover independent CPU loads, actual elapsed intervals, idle-counter
rollover, invalid baselines, missing heaps and memory percentage bounds. Web tests
also check translated CPU/RAM values, progress bars, unavailable/stale values and
one-second polling cadence.
`Test-WifiControl.ps1` uses Visual Studio C++ Build Tools to run the production
Wi-Fi controller against host radio/NVS/crypto doubles. It verifies connection
timing, AP handover and recovery, persistence/reload, unavailable storage,
credential validation, scan results, and debounced BOOT recovery while the
radio is off. It does not validate real Wi-Fi, flash power-loss behavior or AES;
the firmware build links the ESP32's mbedTLS implementation.
The optional language test requires Node.js and uses the actual generated
JavaScript with replacement language values:

```powershell
node -e "import('./Accelerometer/Firmware/Tests/WebLanguageTests.mjs').then(m=>m.testWebLanguage(process.cwd())).then(console.log)"
```

Run `powershell -NoProfile -ExecutionPolicy Bypass -File
Accelerometer/Firmware/Tests/Test-DailyArchive.ps1` from the repository root
for daily archive regression tests (MSVC and Windows `tar` required). These
cover padding, binary content, retries without duplicate members, conflicting
sources, interrupted publication, late additions, damaged archives, UTC day
boundaries, and empty-log selection. On hardware, also check a UTC midnight,
recording/download deferral, full SD cards, and power interruption during archive
creation/publication and source deletion.

Hardware acceptance (still to be performed on the actual setup):

For the separate clocks, use a logic analyzer to verify SCK 46/3/38/12 against
CS 8/7/16/4: only the selected sensor receives clocks while CS is LOW, inactive
clocks stay HIGH, and transfers use mode 3 at 1 MHz. Test all four sensors
together with SD logging. With the sensors connected, verify cold boot, reset,
and BOOT/download entry (GPIO46 must stay LOW during reset for download mode).
The host clock test checks routing order and inactive HIGH latches; electrical
timing and strapping behavior require this hardware check.

1. Power on without an SD card or PC. Check the AP, DHCP, and four live
   charts. Test different mobile and desktop browsers, including direct IP
   access; connect two to four clients in parallel. Check missing time and
   SD status.
2. Insert a FAT32 32 GB card, detect it, and check time synchronization.
   Move each sensor and follow its X/Y/Z values; test all time windows and
   Y-axis scales.
3. Start recording, pause and resume the display, and correct the time during
   recording. Stop and download a CSV; verify twelve integer raw values,
   twelve scaled raw values, twelve dynamic values, twelve inclination angles,
   individual monotonic timestamps, and the unchanged time base. Keep all
   sensors still for the first second after boot or sensor detection. Rotate
   stationary sensors, including inverted poses, and check that dynamic values
   converge near zero while gravity-derived angles follow the new pose.
4. While recording, download an older large file on two clients. Monitor
   heap, sensor FIFO flags, and loss counters; active files must not be
   downloadable or deletable.
5. Cancel a file deletion, then confirm one. Check storage display and list
   pagination with more than 32 files. Test full, missing, removed, and
   faulty cards as well as exFAT; the web interface and USB must remain
   usable.
6. Run a recording for an extended period and compare CSV row count with
   800 Hz divided by the selected recording interval. For a file-splitting
   test, temporarily reduce `SplitBytes` in a
   test copy; verify all part headers and complete rows. Keep production at
   2 GiB.
7. Connect using C#: the AP should disappear, the SD file should close, and
   existing USB charts and PC recording should work. Test disconnect and
   abrupt connection loss followed by AP recovery. Test both USB build
   variants. Verify reported USB/UART type, PSRAM/fallback capacity, queue peak,
   TX/RX rates and maximum send duration during a deliberate short PC pause.
   Compare raw/dynamic/angle values with SD and verify that an interval
   of 1000 gives one USB sample per sensor every 1.25 seconds without false gaps.
8. Simulate power loss only with a disposable test card; then inspect the
   file system on a PC. Buffer loss and FAT corruption are possible.
9. On the status page, scan networks and connect with valid credentials.
   Check the displayed IP, AP shutdown after ten seconds, client access,
   and automatic reconnection after power cycling. Repeat with an open SSID.
10. Use a wrong password or unavailable SSID and verify AP recovery after
    twenty seconds, the red error after rejoining the AP, and AP mode after
    restarting. Disconnect the router after a successful connection and check
    the same recovery. Press and release BOOT while in Client mode, while
    recording, and during USB priority; confirm saved AP mode and clean
    recording closure before restart. A short button bounce must not reset.

Build sizes and software checks actually performed are reported in the
change report. Compilation does not replace electrical checks, captive portal
testing on target devices, or an extended SD card test.
