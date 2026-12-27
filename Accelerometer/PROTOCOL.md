# ACC4 serial protocol, version 1

Transport: native USB CDC or 921600 baud UART, 8N1, no flow control. Both peers
use the same framing; boot-ROM text is discarded by the streaming decoder.
All multibyte values are little-endian. Floating values are IEEE-754 binary32.

## Frame

| Offset | Bytes | Meaning |
| --- | --- | --- |
| 0 | 4 | ASCII `ACC4` |
| 4 | 1 | version = 1 |
| 5 | 1 | message type |
| 6 | 2 | payload length, uint16 |
| 8 | 4 | per-sender packet sequence, uint32, wrapping |
| 12 | length | payload |
| 12 + length | 4 | CRC32/ISO-HDLC over offsets 4 through 11 + length |

CRC: reflected polynomial `0xEDB88320`, initial `0xFFFFFFFF`, final XOR
`0xFFFFFFFF`. Check vector `123456789` -> `0xCBF43926`.
Host payload limit: 4096 bytes; firmware command payload limit: 64 bytes.
No C/C++ struct padding is transmitted. Invalid version, length or CRC causes
resynchronization, not delivery to the application. This is a local serial
integrity protocol, without authentication or retransmission.

## Messages

| Type | Direction | Payload |
| --- | --- | --- |
| 1 `HelloRequest` | PC -> ESP | empty; stop existing streaming and announce profile |
| 2 `Hello` | ESP -> PC | bootId:u32, rateHz:u16, blockSize:u16, sensorMask:u8, profile:u8, channels:u16, configurationId:u32, recordIntervalSamples:u16, link:u8, queueMemory:u8, baud:u32 |
| 3 `Start` | PC -> ESP | empty; clear output queue and stream only with a valid clock lease |
| 4 `Stop` | PC -> ESP | empty; stop streaming and discard queued acquisition data |
| 5 `SyncRequest` | PC -> ESP | nonce:u32 |
| 6 `SyncReply` | ESP -> PC | nonce:u32, receiveEspUs:u64, sendEspUs:u64 |
| 7 `SetClock` | PC -> ESP | nonce:u32, bootId:u32, anchorEspUs:u64, anchorUtcUs:i64, leaseSeconds:u32 |
| 8 `ClockAck` | ESP -> PC | nonce:u32, bootId:u32 |
| 9 `Samples` | ESP -> PC | block header followed by sample records, below |
| 10 `TransportStats` | ESP -> PC | 44-byte diagnostics, once per second while streaming |

Profile 4: four ADXL346 (ADXL345-compatible), IDs 0/1/2/3 = VL/VR/HL/HR.
Each supplies unchanged raw X/Y/Z and dynamic X/Y/Z in m/s², plus X/Y/Z
inclination angles in degrees. `channels = 36`, `configurationId = 0xAD340005`.
The 24-byte Hello carries `recordIntervalSamples` (1–1000) at offset 16,
`link` at 18 (0 UART, 1 native USB CDC), `queueMemory` at 19 (0 internal RAM,
1 PSRAM), and configured UART baud at 20. Baud does not limit native USB CDC.
Firmware and C# must be updated together. Profile 3 used 58-byte float/raw
records and per-record absolute ESP/UTC times; profile 2 interpreted the middle
three channels as Butterworth-smoothed acceleration. These layouts are rejected
by the new host rather than silently misinterpreted.

For each sensor independently, the first 800 samples are averaged while the
sensor rests; no derived samples are emitted until this initialization ends.
The gravity estimate then follows a first-order low-pass on every sample:
`alpha = 1 - exp(-2*pi*cutoffHz*dtSeconds)`,
`gravity += alpha*(raw-gravity)`, `dynamic = raw-gravity`.
`dtSeconds` is the difference of consecutive sensor acquisition timestamps.
Cutoff defaults to 1 Hz and is configurable from 1–399 Hz in the web interface.
Angles use `atan2(gravity_axis, sqrt(other_gravity_axis_1² + other_gravity_axis_2²))`.
These are signed axis inclination angles, not Euler angles; absolute yaw
cannot be measured. Sustained acceleration and tilt cannot be fully separated
without a gyroscope; slow motion is absorbed into the gravity estimate.
SD and USB output select every `recordIntervalSamples`-th processed sample per
sensor. Processing and web live data stay at 800 Hz. `rateHz` in Hello and sample
blocks is the acquisition rate, not the decimated output rate; USB period is
`recordIntervalSamples/rateHz`. Indices advance only for emitted USB samples,
so intentional decimation does not count as a transmission loss.
`sensorMask` bit N indicates a detected sensor N. Firmware announces every
second and responds to explicit requests. Current configuration: 800 Hz per
sensor, blockSize 32. The host rejects unsupported profiles and rates above
1000 Hz/sensor. Hardware pin definitions are in `BoardConfig.h`.
The target board is ESP32-S3 DevKitC-1 N16R8 (16 MB Quad flash, 8 MB Octal PSRAM).
SDA/SDI is driven by one 74HC32 OR gate per sensor: GPIO11 OR that sensor's
active-low CS. With CS low, MOSI passes unchanged; with CS high, SDI stays high.
This gating does not change the serial protocol or require inverted SPI data.

`bootId` is generated on each ESP boot. A changed boot ID requires a fresh
host connection and recording; old clock anchors must never cross ESP boots.

## Clock exchange

PC records host UTC t1 and a monotonic timestamp immediately before sending
`SyncRequest`. ESP captures monotonic t2 on parsing the command and t3 just
before framing its reply. PC measures host elapsed time to receipt t4 using
its monotonic clock, so a host calendar-clock change during the exchange does
not alter measured RTT.

```
deviceProcessing = t3 - t2
networkRoundTrip = hostElapsed - deviceProcessing
utcAtT3 = hostUtcAtT1 + deviceProcessing + networkRoundTrip / 2
```

The host sets the ESP anchor `(t3, utcAtT3)` and starts streaming only after
the matching acknowledgement. Repeated synchronization changes the UTC
mapping without resetting the monotonic timer or sample sequence. Assumed
equal outbound/inbound delay is an estimate; USB scheduling and unequal frame
lengths introduce uncertainty. UTC microseconds are relative to 1970-01-01.

The default period is 30 seconds; rejected/missing exchanges retry after a
second. Negative/impossible processing intervals, stale nonces and elapsed
times over the configured RTT limit are rejected. The clock lease lasts three
configured periods (5–900 seconds allowed on ESP). ESP rejects anchors from
another boot, in its future or more than two seconds old. When the lease
expires it stops streaming. The host detects loss of samples/responses within
five seconds; it does not automatically flash or reconnect a device.

## Sample block

Header (28 bytes): bootId:u32, droppedQueueSamples:u32, count:u16, rateHz:u16,
baseEspUs:u64, baseUtcUs:i64. `count` is 1–32. `baseUtcUs = 0` denotes an
unsynchronized block. Each record is exactly **40 bytes**:

| Offset in record | Type | Field |
| --- | --- | --- |
| 0 | u8 | sensor ID, 0–3 |
| 1 | u8 | flags |
| 2 | u32 | global sample index, wrapping |
| 6 | i32 | signed microseconds relative to baseEspUs |
| 10 | i16 | original X ADC count |
| 12 | i16 | original Y ADC count |
| 14 | i16 | original Z ADC count |
| 16 | f32 | dynamic X acceleration, m/s² |
| 20 | f32 | dynamic Y acceleration, m/s² |
| 24 | f32 | dynamic Z acceleration, m/s² |
| 28 | f32 | X inclination angle, degrees |
| 32 | f32 | Y inclination angle, degrees |
| 36 | f32 | Z inclination angle, degrees |

The host converts original signed raw counts with `count * (0.0039f * 9.80665f)`.
No ADC information is rounded or discarded. Dynamic values and angles remain
binary32 without additional quantization. It reconstructs ESP time as
`baseEspUs + deltaUs`, and synchronized UTC as `baseUtcUs + deltaUs`.
Deltas may be negative because independent sensor FIFOs need not arrive in
capture-time order. Underflow/overflow and invalid UTC ranges are rejected.
A clock-anchor or synchronization-state change flushes the current block;
every sample in a block therefore retains exactly the same UTC value it had
before compact encoding, even across periodic time corrections.

Flags: bit 0 = clock synchronized at acquisition; bit 1 = FIFO overrun detected
for this sensor batch; bit 2 = estimated/reconstructed timestamp. Other bits
are reserved and rejected. ADXL FIFO overrun loses an unknown number of samples;
the overrun flag is not an exact loss count. Queue losses are exact and included
in the cumulative block header. Samples receive their indices before queue
insertion; gaps reveal queue/transport losses. Packet sequence also includes
clock replies and device announcements, so it is not itself a sample-loss count.

Global sample index order follows acquisition-task enqueue order. Acquisition
timestamps are strictly increasing **per sensor**, but need not be globally
sorted across sensors. Backlogged FIFO timestamps after the first sample are
reconstructed with the nominal 1250 µs interval, marked estimated; charts use
the timestamps rather than block arrival times. No simultaneous four-sensor
sample is implied. FIFO-overrun indications and long per-sensor gaps break chart
lines; raw values remain in the CSV.

CRC failures cannot be recovered by this protocol; the host records/display
counts and the next sample-index gap. Host and ESP memory queues are bounded.
The host ends acquisition if its disk queue fills, rather than silently
discarding rows. Disconnect sends Stop and drains already received log blocks.

## Transport statistics

`TransportStats` has these fields in order (44 bytes): `bootId:u32`,
`queueUsed:u32`, `queuePeak:u32`, `queueCapacity:u32`, `maxSendUs:u32`,
`txBytesPerSecond:u32`, `txSamplesPerSecond:u32`, `link:u8`, `queueMemory:u8`,
`recordIntervalSamples:u16`, `totalTxBytes:u64`, `incompleteFrames:u32`.
Queue peak, maximum send duration, total bytes and incomplete frames are
cumulative since boot. Rates use measured elapsed time between reports;
bytes include control/diagnostic framing, samples count complete sample frames.
Send duration measures `Serial.write` and any retry waits, not the physical
arrival of the final byte at the PC. Partial writes are retried with a 250 ms
retry budget; an underlying driver call may itself block longer. An incomplete
frame increments its diagnostic counter; sample sequence gaps and CRC recovery
expose the resulting transport loss.
The host independently measures received bytes/s and samples/s. Its display-ring
skip counter is separate from sensor, ESP queue and transport loss. Display
history reads hold no receiver lock, and display skips do not discard CSV samples.

At interval 1, 3,200 records/s require about 132.5 kB/s including normal block
and status overhead. At interval 3 this is about 44.2 kB/s. A UART at 921,600
baud with 8N1 carries at most 92.16 kB/s, while native USB CDC has no such baud
ceiling. The C# UI reports the link and warns when the selected rate exceeds
UART capacity. New SD settings default to interval 3; saved intervals are retained.
