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
| 2 `Hello` | ESP -> PC | bootId:u32, rateHz:u16, blockSize:u16, sensorMask:u8, profile:u8, channels:u16, configurationId:u32 |
| 3 `Start` | PC -> ESP | empty; clear output queue and stream only with a valid clock lease |
| 4 `Stop` | PC -> ESP | empty; stop streaming and discard queued acquisition data |
| 5 `SyncRequest` | PC -> ESP | nonce:u32 |
| 6 `SyncReply` | ESP -> PC | nonce:u32, receiveEspUs:u64, sendEspUs:u64 |
| 7 `SetClock` | PC -> ESP | nonce:u32, bootId:u32, anchorEspUs:u64, anchorUtcUs:i64, leaseSeconds:u32 |
| 8 `ClockAck` | ESP -> PC | nonce:u32, bootId:u32 |
| 9 `Samples` | ESP -> PC | block header followed by sample records, below |

Profile 2: four ADXL345, IDs 0/1/2/3 = VL/VR/HL/HR. Each supplies its local
raw X/Y/Z and filtered X/Y/Z in m/s², plus X/Y/Z inclination angles in degrees.
Angles are calculated from each current acceleration vector:
`atan2(axis, sqrt(other_axis_1² + other_axis_2²))`. They describe the angle
between each sensor axis and the measured acceleration direction; they are not
Euler angles and do not provide absolute yaw. Angles are always reported as
measured and are never zeroed. `channels = 36`,
`configurationId = 0xAD340003`. The filter is a 2nd-order Butterworth
low-pass with 10 Hz cutoff at 200 Hz per sensor axis.
`sensorMask` bit N indicates a detected sensor N. Firmware announces every
second and responds to explicit requests. Current configuration: 200 Hz per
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

Header (12 bytes): bootId:u32, droppedQueueSamples:u32, count:u16, rateHz:u16.
`count` is 1–32. Each record is exactly **58 bytes**:

| Offset in record | Type | Field |
| --- | --- | --- |
| 0 | u8 | sensor ID, 0–3 |
| 1 | u8 | flags |
| 2 | u32 | global sample index, wrapping |
| 6 | u64 | ESP monotonic acquisition timestamp in microseconds |
| 14 | i64 | capture UTC in microseconds, or zero without valid mapping |
| 22 | f32 | X acceleration, m/s² |
| 26 | f32 | Y acceleration, m/s² |
| 30 | f32 | Z acceleration, m/s² |
| 34 | f32 | filtered X acceleration, m/s² |
| 38 | f32 | filtered Y acceleration, m/s² |
| 42 | f32 | filtered Z acceleration, m/s² |
| 46 | f32 | X inclination angle, degrees |
| 50 | f32 | Y inclination angle, degrees |
| 54 | f32 | Z inclination angle, degrees |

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
reconstructed with the nominal 5000 µs interval, marked estimated; charts use
the timestamps rather than block arrival times. No simultaneous four-sensor
sample is implied. FIFO-overrun indications and long per-sensor gaps break chart
lines; raw values remain in the CSV.

CRC failures cannot be recovered by this protocol; the host records/display
counts and the next sample-index gap. Host and ESP memory queues are bounded.
The host ends acquisition if its disk queue fills, rather than silently
discarding rows. Disconnect sends Stop and drains already received log blocks.
