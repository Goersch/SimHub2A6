using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Windows.Forms.DataVisualization.Charting;
using SimHub2SimRig.Accelerometer;

namespace AccelerometerTests
{
    public static partial class Tests
    {
        static int checks;
        static void Check(bool value, string message) { checks++; if (!value) throw new Exception(message); }
        static void Throws(Action action, string code)
        {
            try { action(); } catch (AcquisitionException error) { Check(error.Code == code, code); return; }
            throw new Exception("Expected " + code);
        }
        static void Wait(Func<bool> condition)
        {
            long until = ClockSync.MonotonicUs + 9000000;
            while (!condition()) { if (ClockSync.MonotonicUs > until) throw new Exception("Wait timed out"); Thread.Sleep(10); }
        }
        static byte[] Hex(string text) { return Enumerable.Range(0, text.Length / 2).Select(i => Convert.ToByte(text.Substring(i * 2, 2), 16)).ToArray(); }
        static void Framing()
        {
            Check(Protocol.Crc(Encoding.ASCII.GetBytes("123456789"), 0, 9) == 0xcbf43926, "Standard CRC32 vector");
            // Independent Python struct/zlib vector, matching the documented wire layout.
            byte[] golden = Hex("41434334010946002a00000078563412020000000100c800020307000000404b4c00000000000000389b786206000000a03f000020c00ae81c410000a03f000020c00ae81c4100004841000034c20000b4427d52b453");
            for (int split = 1; split < golden.Length; split++)
            {
                var decoder = new PacketDecoder(); var packets = new List<Packet>();
                decoder.Feed(golden.Take(split).ToArray(), split, packets.Add);
                Check(packets.Count == 0, "Partial packet must wait");
                decoder.Feed(golden.Skip(split).ToArray(), golden.Length - split, packets.Add);
                Check(packets.Count == 1, "Split packet decoded exactly once");
                SampleBlock block = SampleBlock.Read(packets[0]); Sample sample = block.Samples[0];
                Check(block.BootId == 0x12345678 && block.Dropped == 2 && block.PacketSequence == 42 && block.Rate == 200, "Golden block metadata");
                Check(sample.Sensor == 2 && sample.Index == 7 && sample.EspUs == 5000000 && sample.Synchronized && (sample.Flags & 2) != 0, "Golden sample timestamp and flags");
                Check(sample.Values[0] == 1.25f && sample.Values[1] == -2.5f && Math.Abs(sample.Values[2] - 9.80665f) < 0.00001, "Golden sensor axes");
                Check(sample.Angles[0] == 12.5f && sample.Angles[1] == -45 && sample.Angles[2] == 90, "Golden sensor inclination angles");
                Check(golden.SequenceEqual(Protocol.Encode(packets[0].Type, packets[0].Sequence, packets[0].Payload)), "Host wire encoding agrees with independent fixture");
            }
            byte[] damaged = (byte[])golden.Clone(); damaged[30] ^= 0x80;
            var recovery = new PacketDecoder(); var recovered = new List<Packet>();
            byte[] stream = Encoding.ASCII.GetBytes("ESP-ROM boot text\r\n").Concat(damaged).Concat(golden).Concat(golden).ToArray();
            foreach (byte value in stream) recovery.Feed(new[] { value }, 1, recovered.Add);
            Check(recovered.Count == 2 && recovery.Rejected >= 1, "Recover after boot text and corrupt CRC");
            var malformed = new Packet { Payload = new byte[12], Type = PacketType.Samples };
            Throws(() => SampleBlock.Read(malformed), "samples_invalid");
            byte[] invalidSensor = golden.Skip(12).Take(70).ToArray(); invalidSensor[12] = 4;
            Throws(() => SampleBlock.Read(new Packet { Payload = invalidSensor }), "samples_invalid");
            byte[] invalidValue = golden.Skip(12).Take(70).ToArray(); Array.Copy(BitConverter.GetBytes(float.NaN), 0, invalidValue, 34, 4);
            Throws(() => SampleBlock.Read(new Packet { Payload = invalidValue }), "samples_invalid");
            byte[] invalidAngle = golden.Skip(12).Take(70).ToArray(); Array.Copy(BitConverter.GetBytes(float.PositiveInfinity), 0, invalidAngle, 58, 4);
            Throws(() => SampleBlock.Read(new Packet { Payload = invalidAngle }), "samples_invalid");
            foreach (long utc in new[] { -1L, 0L, 253402300800000000L }) {
                byte[] invalidTime = golden.Skip(12).Take(70).ToArray(); Array.Copy(BitConverter.GetBytes(utc), 0, invalidTime, 26, 8);
                Throws(() => SampleBlock.Read(new Packet { Payload = invalidTime }), "samples_invalid");
            }
            byte[] unsynchronized = golden.Skip(12).Take(70).ToArray(); unsynchronized[13] = 0;
            Throws(() => SampleBlock.Read(new Packet { Payload = unsynchronized }), "samples_invalid");
            Array.Clear(unsynchronized, 26, 8);
            Check(!SampleBlock.Read(new Packet { Payload = unsynchronized }).Samples[0].Synchronized, "Unsynchronized samples require zero UTC");
        }
        static void Synchronization()
        {
            var sync = new ClockSync(); sync.Request();
            byte[] reply = Protocol.Payload(w => { w.Write(sync.Nonce); w.Write(5000000UL); w.Write(5001000UL); });
            byte[] adjustment = sync.ReplyAt(reply, 77, 100, 90, sync.SentMono + 11000);
            using (var reader = Protocol.Reader(adjustment))
            {
                Check(reader.ReadUInt32() == sync.Nonce && reader.ReadUInt32() == 77 && reader.ReadUInt64() == 5001000, "Clock anchor and boot identity");
                long utc = reader.ReadInt64(); Check(Math.Abs(utc - ClockSync.UtcUs) < 100000, "UTC anchor close to host clock");
                Check(reader.ReadUInt32() == 90 && sync.RoundTripMs == 10, "Device processing excluded from RTT");
            }
            Check(sync.ReplyAt(reply, 77, 100, 90, sync.SentMono + 11000) == null, "Duplicate sync response ignored");
            sync.Request(); reply = Protocol.Payload(w => { w.Write(sync.Nonce); w.Write(5000000UL); w.Write(5001000UL); });
            Check(sync.ReplyAt(reply, 77, 100, 90, sync.SentMono + 110000) == null, "High latency sync rejected");
            sync.Request(); reply = Protocol.Payload(w => { w.Write(sync.Nonce + 1); w.Write(5000000UL); w.Write(5001000UL); });
            Check(sync.ReplyAt(reply, 77, 100, 90, sync.SentMono + 11000) == null, "Stale nonce rejected");
        }
        static Sample MakeSample(int sensor, uint index, ulong time, float value)
        {
            var sample = new Sample { Sensor = (byte)sensor, Index = index, EspUs = time, UtcUs = 1797120000000000L + (long)time, Flags = 1 };
            sample.Values[0] = value; sample.Values[1] = -value; sample.Values[2] = 9.80665f;
            sample.FilteredValues[0] = value; sample.FilteredValues[1] = -value; sample.FilteredValues[2] = 9.80665f;
            sample.Angles[0] = value; sample.Angles[1] = -value; sample.Angles[2] = 90;
            return sample;
        }
        static void Logging(string root)
        {
            Check(Enumerable.Range(0, 4).Select(CsvLog.SensorCode).SequenceEqual(new[] { "VL", "VR", "HR", "HL" }), "C# app maps ports 1-4 to VL, VR, HR, HL");
            var block = new SampleBlock { BootId = 99, Dropped = 3, PacketSequence = 4, Rate = 200, Samples = new[] { MakeSample(0, 1, 2000000, 1.234567f), MakeSample(3, 2, 2005000, -5) } };
            block.Samples[0].Flags |= 4;
            block.Samples[1].Flags = 2; block.Samples[1].UtcUs = 0;
            string path, other;
            using (var first = new CsvLog(root))
            using (var second = new CsvLog(root)) { path = first.FilePath; other = second.FilePath; first.Add(block); }
            Check(path != other, "Unique log paths for simultaneous sessions");
            Check(System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(path), @"^\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}(?:_\d+)?\.csv$"), "SimHub filename convention");
            string[] lines = File.ReadAllLines(path); Check(lines.Length == 3, "All queued rows flushed on close");
            string[] row = lines[1].Split(';'); Check(row.Length == 26 && row[5] == "VL" && row[6] == "1.234567" && row[9] == "1" && row[11] == "1" && row[12] == "3" && row[23] == "1.234567" && row[25] == "90", "CSV includes invariant acceleration and unzeroed angles alongside timestamp and loss metadata");
            Check(row.Skip(17).Take(6).All(value => value == ""), "Zeroed CSV columns stay empty before zeroing");
            row = lines[2].Split(';'); Check(row[0] == "" && row[1] == "" && row[5] == "HL" && row[9] == "0" && row[10] == "1", "Unsynchronized timestamps remain empty; FIFO loss retained");
        }
        static void DualLogging(string root)
        {
            var block = new SampleBlock { BootId = 99, Samples = Enumerable.Range(0, 4).Select(i => MakeSample(i, (uint)i, 2000001, i + 1)).ToArray() };
            double[][] offsets = { new[] { 0.25, -0.5, 9.0 }, new[] { 2.0, -2.0, 9.80665 }, null, new[] { 1.0, -3.0, 10.0 } };
            double[][] original = offsets.Select(row => row == null ? null : (double[])row.Clone()).ToArray();
            string path;
            using (var log = new CsvLog(root)) {
                path = log.FilePath; log.Add(block); log.Add(block, offsets);
                foreach (double[] row in offsets.Where(row => row != null)) for (int axis = 0; axis < 3; axis++) row[axis] += 10;
                log.Add(block, offsets);
            }
            string[] lines = File.ReadAllLines(path);
            Check(lines.Length == 13 && lines[0].Split(';').Skip(14).Take(3).SequenceEqual(new[] { "X_filtered_m_s2", "Y_filtered_m_s2", "Z_filtered_m_s2" }) && lines[0].Split(';').Skip(23).SequenceEqual(new[] { "X_angle_deg", "Y_angle_deg", "Z_angle_deg" }), "CSV appends named filtered and angle channels");
            for (int pass = 0; pass < 3; pass++) for (int sensor = 0; sensor < 4; sensor++) {
                string[] row = lines[1 + pass * 4 + sensor].Split(';');
                for (int axis = 0; axis < 3; axis++) {
                    Check(row[6 + axis] == block.Samples[sensor].Values[axis].ToString("R", System.Globalization.CultureInfo.InvariantCulture), "Raw CSV data remains unchanged across zeroing");
                    Check(row[23 + axis] == block.Samples[sensor].Angles[axis].ToString("R", System.Globalization.CultureInfo.InvariantCulture), "CSV angles remain unzeroed across acceleration zeroing");
                    if (pass == 0 || original[sensor] == null) Check(row[17 + axis] == "", "No invented zeroed values for a sensor without zeroing");
                    else Check(Math.Abs(double.Parse(row[17 + axis], System.Globalization.CultureInfo.InvariantCulture) - (block.Samples[sensor].Values[axis] - original[sensor][axis] - (pass == 2 ? 10 : 0))) < 0.000000001, "Queued CSV samples retain their own per-sensor per-axis offset snapshot");
                }
            }
        }
        static void SessionZeroedLogging(string root)
        {
            string path;
            using (var session = new Session(new Settings(root), new FakeEsp())) {
                session.Start(); Wait(() => session.Snapshot().Streaming);
                session.SetRecording(true); Wait(() => session.Snapshot().Recording && session.Snapshot().Received >= 12);
                path = session.Snapshot().FilePath;
                double[][] offsets = Enumerable.Range(0, 4).Select(sensor => new[] { 1.25 + sensor, -2.5, (double)9.80665f }).ToArray();
                session.SetZeroing(offsets);
                foreach (double[] row in offsets) row[0] = 1000;
                long received = session.Snapshot().Received;
                Wait(() => session.Snapshot().Received > received + 8);
                session.SetRecording(false); Wait(() => !session.Snapshot().Recording);
                Check(session.Snapshot().Samples.All(sample => sample.Values[0] == 1.25f + sample.Sensor), "CSV correction preserves the raw history used for future zeroing");
            }
            string[][] rows = File.ReadAllLines(path).Skip(1).Select(line => line.Split(';')).ToArray();
            Check(rows.Any(row => row[17] == "") && rows.Any(row => row[17] == "0"), "Zeroing during recording affects subsequent CSV rows without rewriting earlier rows");
            Check(rows.Where(row => row[17] != "").All(row => row.Skip(17).Take(3).All(value => double.Parse(value, System.Globalization.CultureInfo.InvariantCulture) == 0)), "Session records zeroed XYZ alongside raw values using a copied offset");
        }
        static void Reduction()
        {
            var samples = Enumerable.Range(0, 12000).Select(i => MakeSample(0, (uint)i, (ulong)i * 5000 + 1, i == 7123 ? 100 : 0)).ToArray();
            PlotPoint[] points = ChartData.Reduce(samples, 0, 0, 60000000, 60, 400);
            Check(points.Length <= 400 && points.Any(p => p.Y == 100), "Decimation bounds chart work while preserving peak");
            samples[7123].Angles[0] = 73;
            Check(ChartData.Reduce(samples, 0, 0, 60000000, 60, 400, true, true).Any(p => p.Y == 73), "Angle chart reduction selects unfiltered angle samples");
            Check(points.All(p => p.X >= -60 && p.X <= 0), "60 second chart range");
            Check(ChartData.Reduce(samples, 1, 0, 60000000, 60, 400).Length == 0, "Sensor chart isolation");
            samples[7123].Flags |= 2;
            Check(ChartData.Reduce(samples, 0, 0, 60000000, 60, 400).Any(p => p.Gap), "FIFO overrun introduces visible chart gap");
        }
        static void Zeroing()
        {
            Check(ChartData.ZeroingMeans(new Sample[0]) == null, "Empty history cannot be zeroed");
            var samples = Enumerable.Range(0, 4).SelectMany(sensor => Enumerable.Range(0, 601)
                .Select(i => MakeSample(sensor, (uint)i, (ulong)i * 10000 + 1, i < 400 ? 999 : sensor * 10 + i - 400))).ToArray();
            double[][] means = ChartData.ZeroingMeans(samples);
            for (int sensor = 0; sensor < 4; sensor++) {
                Check(means[sensor][0] == sensor * 10 + 100 && means[sensor][1] == -means[sensor][0] && Math.Abs(means[sensor][2] - 9.80665) < 0.00001, "Independent two-second mean for all sensor axes");
            }
            Check(ChartData.ZeroingMeans(samples.Where(s => s.EspUs > 5000000).ToArray()) == null, "Zeroing waits for two seconds of history");
            Check(ChartData.ZeroingMeans(samples.Where(s => s.Sensor != 1).ToArray())[1] == null, "Missing sensor has no invented offset");
            Check(samples[0].Values[0] == 999, "Zeroing does not modify recorded raw samples");
            double[][] initial = ChartData.ZeroingMeans(samples, false, true);
            Check(initial.All(row => row[0] == 999), "Startup zeroing uses the first two seconds even when the first UI refresh arrives later");
            var boundary = new[] { MakeSample(0, 0, 0, 7), MakeSample(0, 1, 2000000, 999) };
            Check(ChartData.ZeroingMeans(boundary, false, true)[0][0] == 7, "The sample at the startup window boundary is excluded from the mean");
        }
        static void ThresholdSettings(string root)
        {
            string path = Path.Combine(root, "INI", "Accelerometer.ini"), original = File.ReadAllText(path);
            try {
                File.WriteAllText(path, Regex.Replace(original, @"(?m)^max(?:max)?\s*=[^\r\n]*\r?\n?", ""));
                var settings = new Settings(root);
                Check(settings.Max == 10 && settings.MaxMax == 20, "Legacy configuration defaults to thresholds 10 and 20");
                settings.SaveThresholds(12.345m, 23.456m);
                var loaded = new Settings(root);
                Check(loaded.Max == 12.345m && loaded.MaxMax == 23.456m, "Fractional thresholds survive configuration reload");
                Check(loaded.Port == settings.Port && loaded.Baud == settings.Baud && loaded.Fqbn == settings.Fqbn, "Saving thresholds preserves serial and firmware configuration");
                settings.SavePort("COM999");
                Check(new Settings(root).MaxMax == 23.456m, "Saving COM port preserves thresholds");
                settings.SaveThresholds(5, 6);
                Check(Regex.Matches(File.ReadAllText(path), @"(?m)^max\s*=").Count == 1 && new Settings(root).Max == 5, "Threshold edits replace existing entries");
                Throws(() => settings.SaveThresholds(-1, 20), "settings_invalid");
                File.WriteAllText(path, Regex.Replace(File.ReadAllText(path), @"(?m)^max\s*=.*$", "max = NaN"));
                Throws(() => new Settings(root), "settings_invalid");
            }
            finally { File.WriteAllText(path, original); }
        }
        sealed class FakeEsp : ITransport
        {
            readonly BlockingCollection<byte[]> incoming = new BlockingCollection<byte[]>();
            readonly PacketDecoder commands = new PacketDecoder();
            byte[] current; int offset;
            uint sequence, index; long nextBlock, anchorUtc; ulong anchorEsp;
            public uint Boot = 0x12345678;
            public float ValueOffset;
            public int SyncRequests, Starts, Stops;
            public bool IsOpen { get; private set; }
            bool streaming;
            public void Open() { IsOpen = true; }
            public void Close() { IsOpen = false; }
            public void Dispose() { Close(); }
            ulong EspNow { get { return (ulong)ClockSync.MonotonicUs; } }
            void Emit(PacketType type, byte[] payload) { incoming.Add(Protocol.Encode(type, sequence++, payload)); }
            public void Hello() { Emit(PacketType.Hello, Protocol.Payload(w => { w.Write(Boot); w.Write((ushort)200); w.Write((ushort)32); w.Write((byte)15); w.Write((byte)2); w.Write((ushort)36); w.Write(0xAD340003u); })); }
            void Samples()
            {
                ulong time = EspNow;
                Emit(PacketType.Samples, Protocol.Payload(w => {
                    w.Write(Boot); w.Write(0u); w.Write((ushort)4); w.Write((ushort)200);
                    for (int sensor = 0; sensor < 4; sensor++) {
                        if (index == 4) index += 2;
                        w.Write((byte)sensor); w.Write((byte)1); w.Write(++index); w.Write(time); w.Write(anchorUtc + (long)time - (long)anchorEsp);
                        w.Write(1.25f + sensor + ValueOffset); w.Write(-2.5f); w.Write(9.80665f);
                        w.Write(1.25f + sensor + ValueOffset); w.Write(-2.5f); w.Write(9.80665f);
                        w.Write(10.0f + sensor); w.Write(-20.0f); w.Write(30.0f);
                    }
                })); nextBlock = ClockSync.MonotonicUs + 100000;
            }
            public int Read(byte[] buffer, int start, int count)
            {
                if (current == null) {
                    if (streaming && ClockSync.MonotonicUs >= nextBlock) Samples();
                    if (!incoming.TryTake(out current, 50)) throw new TimeoutException(); offset = 0;
                }
                int size = Math.Min(7, Math.Min(count, current.Length - offset)); Array.Copy(current, offset, buffer, start, size); offset += size;
                if (offset == current.Length) current = null; return size;
            }
            public void Write(byte[] buffer, int start, int count)
            {
                byte[] bytes = buffer.Skip(start).Take(count).ToArray();
                commands.Feed(bytes, bytes.Length, packet => {
                    if (packet.Type == PacketType.HelloRequest) Hello();
                    if (packet.Type == PacketType.SyncRequest) { SyncRequests++; ulong now = EspNow; Emit(PacketType.SyncReply, Protocol.Payload(w => { w.Write(BitConverter.ToUInt32(packet.Payload, 0)); w.Write(now); w.Write(now); })); }
                    if (packet.Type == PacketType.SetClock) {
                        anchorEsp = BitConverter.ToUInt64(packet.Payload, 8); anchorUtc = BitConverter.ToInt64(packet.Payload, 16);
                        Emit(PacketType.ClockAck, Protocol.Payload(w => { w.Write(BitConverter.ToUInt32(packet.Payload, 0)); w.Write(Boot); }));
                    }
                    if (packet.Type == PacketType.Start) { Starts++; streaming = true; }
                    if (packet.Type == PacketType.Stop) { Stops++; streaming = false; }
                });
            }
        }
        static void EndToEnd(string root)
        {
            var esp = new FakeEsp(); string path;
            using (var session = new Session(new Settings(root), esp))
            {
                session.Start(); Wait(() => session.Snapshot().Received >= 8);
                var view = session.Snapshot(); Check(view.Error == null && view.Synchronized && view.Missing == 2, "End-to-end handshake, UTC sync and sample loss accounting");
                Check(view.Samples.Select(s => s.Sensor).Distinct().Count() == 4 && view.Samples.All(s => s.Synchronized), "All four sensors received with capture UTC");
                Check(!view.Recording && view.FilePath == null, "Connecting streams live samples without creating a recording");
                Check(session.SetRecording(true), "Manual recording can start after streaming begins");
                Wait(() => session.Snapshot().Recording);
                Wait(() => esp.SyncRequests >= 2); Wait(() => session.Snapshot().Synchronized);
                Check(esp.Starts == 1, "Periodic clock sync does not restart acquisition"); path = session.Snapshot().FilePath;
            }
            Check(esp.Stops == 1 && File.ReadAllLines(path).Length >= 9, "Stop command and log draining on disconnect");
            esp = new FakeEsp();
            using (var session = new Session(new Settings(root), esp))
            {
                session.Start(); Wait(() => session.Snapshot().Received >= 4); esp.Boot++; esp.Hello();
                Wait(() => !session.Snapshot().Running);
                var error = session.Snapshot().Error as AcquisitionException;
                Check(error != null && error.Code == "device_restarted", "ESP reboot stops current recording and requires reconnect");
            }
        }
        static void RecordingSynchronization(string root)
        {
            int zeroings = 0;
            var control = new RecordingControl(samples => {
                if (ChartData.ZeroingMeans(samples) == null) return false;
                zeroings++; return true;
            });
            var idle = new ComRecordingState(true, false);
            var first = new ComRecordingState(true, true, "pid:first.csv");
            using (var session = new Session(new Settings(root), new FakeEsp())) {
                Check(!session.SetRecording(true), "Recording cannot start before connection");
                session.Start(); Wait(() => session.Snapshot().Streaming);
                control.Update(session, idle);
                Check(!session.Snapshot().RecordingRequested, "An idle COM does not trigger a recording");
                control.Toggle(session); Wait(() => session.Snapshot().Recording);
                Check(zeroings == 0, "Manual recording start does not run automatic zeroing");
                string manual = session.Snapshot().FilePath;
                Wait(() => session.Snapshot().Received >= 12);
                control.Update(session, idle);
                Check(session.Snapshot().RecordingRequested, "Unchanged idle COM status leaves manual recording active");
                control.Toggle(session); Wait(() => !session.Snapshot().Recording);
                int rows = File.ReadAllLines(manual).Length;
                long received = session.Snapshot().Received;
                Wait(() => session.Snapshot().Received > received + 8);
                Check(File.ReadAllLines(manual).Length == rows && rows > 1, "Stop drains CSV without stopping live acquisition or appending idle data");
                control.Update(session, first);
                Wait(() => { control.Update(session, first); return session.Snapshot().Recording; });
                Check(zeroings == 1, "COM start zeroes before beginning its recording");
                string linked = session.Snapshot().FilePath;
                Check(linked != manual, "COM start opens a separate recording");
                control.Update(session, first);
                Check(zeroings == 1, "Repeated active COM status does not zero again");
                Check(session.Snapshot().FilePath == linked, "Repeated COM state is idempotent");
                control.Toggle(session); Wait(() => !session.Snapshot().Recording);
                control.Update(session, first);
                Check(!session.Snapshot().RecordingRequested, "Manual stop overrides the current COM segment");
                control.Update(session, idle); control.Update(session, new ComRecordingState(true, true, "pid:second.csv"));
                Wait(() => session.Snapshot().Recording);
                string second = session.Snapshot().FilePath;
                Check(second != linked, "COM resume creates a new file");
                Check(zeroings == 2, "COM resume performs fresh zeroing");
                control.Update(session, new ComRecordingState(true, true, "pid:third.csv"));
                Wait(() => session.Snapshot().Recording && session.Snapshot().FilePath != second);
                Check(zeroings == 3, "New COM file zeroes even when the previous COM recording was active");
                control.Update(session, new ComRecordingState()); Wait(() => !session.Snapshot().Recording);
                Check(session.Snapshot().Running, "Losing COM stops linked recording while preserving acquisition");
                control.Toggle(session); Wait(() => session.Snapshot().Recording);
                control.Update(session, new ComRecordingState());
                Check(session.Snapshot().RecordingRequested, "Unavailable COM permits standalone manual recording");
                control.Update(session, first); control.Update(session, idle);
                Wait(() => !session.Snapshot().Recording);
                Check(!session.Snapshot().RecordingRequested, "COM stop closes the parallel recording");
            }
            using (var session = new Session(new Settings(root), new FakeEsp())) {
                int previous = zeroings;
                control.Update(session, first);
                session.Start(); Wait(() => session.Snapshot().Streaming);
                control.Update(session, first);
                Check(control.WaitingForComStart && !session.Snapshot().RecordingRequested && zeroings == previous, "COM start waits for full two-second zeroing history after reconnect");
                control.Update(session, idle);
                Check(!control.WaitingForComStart && !session.Snapshot().RecordingRequested, "COM stop cancels pending automatic zeroing/start");
                control.Update(session, first); control.Toggle(session);
                Check(!control.WaitingForComStart && session.Snapshot().RecordingRequested && zeroings == previous, "Manual start cancels pending COM start without automatic zeroing");
                control.Toggle(session); control.Update(session, idle);
                Wait(() => { control.Update(session, first); return session.Snapshot().Recording && zeroings > previous; });
                Check(zeroings == previous + 1, "Reconnected COM recording zeroes exactly once");
                Check(session.Snapshot().RecordingRequested, "An active COM recording is followed after ESP reconnects");
            }
        }
        static void ComRecordingIpc()
        {
            string pipeName = "Accelerometer.RecordingTest." + Guid.NewGuid().ToString("N");
            using (var pipe = new System.IO.Pipes.NamedPipeServerStream(pipeName, System.IO.Pipes.PipeDirection.InOut)) {
                var server = System.Threading.Tasks.Task.Run(() => {
                    pipe.WaitForConnection();
                    using (var reader = new StreamReader(pipe, Encoding.UTF8, false, 4096, true))
                    using (var writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, true) { AutoFlush = true }) {
                        var request = SimHub2SimRig.Shared.Json.Decode<SimHub2SimRig.Shared.Request>(reader.ReadLine());
                        if (request.Operation != "recording.status" || request.HmiSession != null) throw new Exception("Unexpected recording observer request");
                        writer.WriteLine(SimHub2SimRig.Shared.Json.Encode(new SimHub2SimRig.Shared.Reply { Ok = true, Status = new SimHub2SimRig.Shared.Status { ProcessId = 42, Recording = true, RecordingFile = "first.csv" } }));
                    }
                });
                ComRecordingState state = ComRecordingState.Read(new SimHub2SimRig.Shared.ComClient(pipeName));
                server.Wait();
                Check(state.Available && state.Recording && state.Id == "42:first.csv", "Accelerometer reads COM recording identity through the real named-pipe protocol");
            }
            ComRecordingState next = new ComRecordingState(true, true, "monitor.csv");
            using (var monitor = new ComRecordingMonitor(() => {
                ComRecordingState value = Interlocked.CompareExchange(ref next, null, null);
                if (value == null) throw new IOException("Simulated COM loss");
                return value;
            })) {
                Wait(() => monitor.State.Recording);
                Interlocked.Exchange(ref next, null);
                Wait(() => !monitor.State.Available);
                Check(!monitor.State.Recording, "Background IPC monitor reports unavailable after COM failure");
            }
        }
        static void ToolWorkflow(string root)
        {
            string trace = Path.Combine(root, "tool-trace.txt");
            Environment.SetEnvironmentVariable("ACCELEROMETER_FAKE_CLI_TRACE", trace);
            string executable = System.Reflection.Assembly.GetExecutingAssembly().Location;
            try
            {
                using (var tool = new FirmwareTool()) tool.CompileAndUpload(root, executable, "esp32:esp32:esp32s3", "COM999", line => { }, stage => { });
                string[] calls = File.ReadAllLines(trace);
                Check(calls.Length == 2 && calls[0].StartsWith("compile|") && calls[1].StartsWith("upload|"), "Compile precedes upload, using selected port");
                Check(calls[1].Contains("|COM999|") && calls[1].Contains("|--input-dir|"), "Upload uses explicit port and compiled output");
                File.Delete(trace); Environment.SetEnvironmentVariable("ACCELEROMETER_FAKE_CLI_FAIL", "1");
                using (var tool = new FirmwareTool()) Throws(() => tool.CompileAndUpload(root, executable, "esp32:esp32:esp32s3", "COM999", line => { }, stage => { }), "firmware_failed");
                Check(File.ReadAllLines(trace).Length == 1, "Failed compile prevents upload");
                using (var tool = new FirmwareTool()) Throws(() => tool.CompileAndUpload(root, executable, "board", "", line => { }, stage => { }), "select_port");
            }
            finally { Environment.SetEnvironmentVariable("ACCELEROMETER_FAKE_CLI_TRACE", null); Environment.SetEnvironmentVariable("ACCELEROMETER_FAKE_CLI_FAIL", null); }
        }
        static IEnumerable<Control> Descendants(Control control) { foreach (Control child in control.Controls) { yield return child; foreach (Control nested in Descendants(child)) yield return nested; } }
        static void SetLanguage(string file, string key, string value)
        {
            string text = File.ReadAllText(file);
            text = Regex.Replace(text, @"(?ms)(^\[Accelerometer\]\r?\n)(.*?)(?=^\[|\z)", section => section.Groups[1].Value + Regex.Replace(section.Groups[2].Value, @"(?m)^" + Regex.Escape(key) + @"\s*=.*$", entry => key + " = " + value));
            File.WriteAllText(file, text);
        }
        static void LanguageGuard(string repository, string root)
        {
            string fixture = Path.Combine(root, "language-guard");
            Directory.CreateDirectory(Path.Combine(fixture, "INI")); Directory.CreateDirectory(Path.Combine(fixture, "CSharp", "HMI")); Directory.CreateDirectory(Path.Combine(fixture, "Accelerometer", "CSharp"));
            string catalog = Path.Combine(fixture, "INI", "Language.ini"), source = Path.Combine(fixture, "Accelerometer", "CSharp", "MainForm.cs");
            File.Copy(Path.Combine(root, "INI", "Language.ini"), catalog);
            string valid = "label.Text = language.T(\"title\"); throw new AcquisitionException(\"samples_invalid\"); language.F(\"window_value\", \"seconds\", 10);";
            Func<bool> audit = () => {
                using (var process = Process.Start(new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File " + FirmwareTool.Quote(Path.Combine(repository, "CSharp", "Tests", "check_hmi_language.ps1")) + " -RepositoryRoot " + FirmwareTool.Quote(fixture)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })) {
                    var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
                    if (!process.WaitForExit(10000)) { process.Kill(); throw new Exception("Language guard timeout"); }
                    System.Threading.Tasks.Task.WaitAll(stdout, stderr); return process.ExitCode == 0;
                }
            };
            File.WriteAllText(source, valid); Check(audit(), "Guard accepts localized Accelerometer controls and codes");
            File.WriteAllText(source, valid + " label.Text = \"Untranslated\";"); Check(!audit(), "Guard rejects Accelerometer visible literals");
            File.WriteAllText(source, valid + " throw new AcquisitionException(\"missing_code\");"); Check(!audit(), "Guard checks dynamic acquisition error codes");
            File.WriteAllText(source, valid); SetLanguage(catalog, "window_value", "{wrong}"); Check(!audit(), "Guard checks Accelerometer format placeholders");
            File.Copy(Path.Combine(root, "INI", "Language.ini"), catalog, true);
            File.WriteAllText(catalog, Regex.Replace(File.ReadAllText(catalog), @"(?m)^sensor_hr\s*=.*\r?\n", "")); Check(!audit(), "Guard covers dynamic sensor key family");
            File.Copy(Path.Combine(root, "INI", "Language.ini"), catalog, true);
            File.WriteAllText(catalog, Regex.Replace(File.ReadAllText(catalog), @"(?m)^axis_z\s*=.*\r?\n", "")); Check(!audit(), "Guard covers dynamic axis key family");
            File.Copy(Path.Combine(root, "INI", "Language.ini"), catalog, true);
            File.WriteAllText(Path.Combine(fixture, "Accelerometer", "CSharp", "Settings.cs"), "public string AxisName(int axis) { return T(\"position_front\"); }");
            Check(audit(), "Guard accepts the Language.AxisName helper's localized axis key");
            File.WriteAllText(catalog, Regex.Replace(File.ReadAllText(catalog), @"(?m)^position_front\s*=.*\r?\n", ""));
            Check(!audit(), "Guard rejects missing named COM axis keys referenced by Language.AxisName");
            File.Copy(Path.Combine(root, "INI", "Language.ini"), catalog, true);
            var language = new Language(root);
            Check(language.Error(new IOException("External USB detail 42")).Contains("External USB detail 42"), "External error template retains raw diagnostic details");
            foreach (string file in Directory.GetFiles(Path.Combine(repository, "Accelerometer", "CSharp"), "*.cs"))
                foreach (Match code in Regex.Matches(File.ReadAllText(file), "new AcquisitionException\\(\"(?<code>[^\"]+)\"")) {
                    string key = code.Groups["code"].Value;
                    Check(language.Error(key == "log_write_failed" ? new AcquisitionException(key, new IOException("External USB detail 42")) : new AcquisitionException(key)) != key, "Acquisition error code resolves to visible language text: " + key);
                }
        }
        static void Ui(string root)
        {
            string file = Path.Combine(root, "INI", "Language.ini");
            SetLanguage(file, "axis_x", "Translated horizontal X axis");
            SetLanguage(file, "sensor_vl", "Translated front left accelerometer with a long title");
            SetLanguage(file, "sensor_vr", "Translated front right accelerometer with a long title");
            SetLanguage(file, "sensor_hr", "Translated rear right accelerometer with a long title");
            SetLanguage(file, "sensor_hl", "Translated rear left accelerometer with a long title");
            SetLanguage(file, "acceleration_unit", "metres per second squared");
            SetLanguage(file, "acceleration_unit_symbol", "Translated m/s²");
            SetLanguage(file, "angle_unit", "degrees");
            SetLanguage(file, "angle_unit_symbol", "Translated degrees");
            SetLanguage(file, "chart_type", "Translated chart display values");
            SetLanguage(file, "acceleration", "Translated acceleration values");
            SetLanguage(file, "angles", "Translated unzeroed angle values");
            SetLanguage(file, "sensor_chart_title", "Translated chart: {sensor} ({unit})");
            foreach (string key in new[] { "position_front", "position_center", "position_rear", "position_front_left", "position_front_right", "position_rear_right", "position_rear_left" })
                SetLanguage(file, key, "Translated motion position with a long chart title " + key);
            SetLanguage(file, "title", "Localized acceleration measurement");
            SetLanguage(file, "menu_tools", "Translated configuration tools");
            SetLanguage(file, "menu_firmware", "Translated firmware maintenance");
            SetLanguage(file, "zeroing", "Translated zero all sensor axes using two seconds of measurements");
            SetLanguage(file, "use_filtered", "Translated use low-pass filtered acceleration values");
            SetLanguage(file, "max", "Translated warning limit [metres per second squared]");
            SetLanguage(file, "maxmax", "Translated upper warning limit [metres per second squared]");
            SetLanguage(file, "port", "Translated ESP32 serial communication port");
            SetLanguage(file, "refresh_ports", "Translated refresh available serial ports");
            SetLanguage(file, "connect", "Translated open serial connection");
            SetLanguage(file, "firmware_upload", "Translated compile and transfer ESP32 firmware");
            SetLanguage(file, "cli", "Translated Arduino command line executable");
            SetLanguage(file, "board", "Translated complete ESP32 board profile");
            SetLanguage(file, "disconnect", "Translated disconnect");
            SetLanguage(file, "receiving", "Translated receiving all four acceleration sensors");
            SetLanguage(file, "recording_start", "Translated start recording all acceleration sensor samples");
            SetLanguage(file, "recording_stop", "Translated stop recording all acceleration sensor samples");
            SetLanguage(file, "recording_active", "Translated CSV recording is active");
            SetLanguage(file, "recording_starting", "Translated CSV recording is starting");
            SetLanguage(file, "recording_zeroing", "Translated automatic zeroing is waiting for two complete seconds of acceleration measurements before starting the COM synchronized CSV recording");
            SetLanguage(file, "recording_idle", "Translated CSV recording is stopped");
            SetLanguage(file, "com_available", "Translated COM recording synchronization connected");
            SetLanguage(file, "com_unavailable", "Translated COM synchronization unavailable, manual recording available");
            SetLanguage(file, "no_recording_file", "Translated no CSV recorded yet");
            SetLanguage(file, "recording_summary", "Translated recording state: {state} | Translated COM connection: {sync} | Translated latest acceleration CSV file: {file}");
            SetLanguage(file, "log_write_failed", "Translated recording failure with external diagnostic: {error}");
            SetLanguage(file, "firmware_uploading", "Translated firmware transfer in progress");
            SetLanguage(file, "firmware_complete", "Translated firmware transfer complete");
            SetLanguage(file, "firmware_failed", "Translated firmware tool failure");
            SetLanguage(file, "statistics", "Measured sensors: {sensors} | Acquisition frequency: {rate} Hz/sensor | Received samples: {samples} | Missing samples: {missing} | ESP queue losses: {dropped} | Rejected protocol frames: {rejected} | Sensor FIFO loss flags: {overruns} | Clock synchronization: {sync} (Round-trip time {rtt:F2} ms)");
            var language = new Language(root);
            var comState = new ComRecordingState();
            using (var form = new MainForm(new Settings(root), language, port => new FakeEsp(), () => Interlocked.CompareExchange(ref comState, null, null), () => null))
            {
                Exception failure = null;
                form.StartPosition = FormStartPosition.Manual; form.Location = new Point(-30000, -30000); form.Opacity = 0;
                form.Shown += (sender, shown) => form.BeginInvoke(new Action(() => {
                    // Keep a real outer message loop alive while nested checks pump messages.
                    try {
                        Check(SynchronizationContext.Current is WindowsFormsSynchronizationContext && Application.MessageLoop, "UI checks run under the real STA WinForms message loop");
                        Check(form.Text == language.T("title"), "Translated application title");
                        var recording = Descendants(form).OfType<Button>().Single(c => c.Name == "recording");
                        var recordingStatus = Descendants(form).OfType<Label>().Single(c => c.Name == "recordingStatus");
                        var recordingView = new SessionView { Samples = new Sample[0], Running = true, Streaming = true };
                        form.ShowSession(recordingView);
                        Check(recording.Enabled && recording.Text == language.T("recording_start"), "Idle recording button uses edited start caption");
                        Check(recordingStatus.Text == language.F("recording_summary", "state", language.T("recording_idle"), "sync", language.T("com_unavailable"), "file", language.T("no_recording_file")), "Idle recording summary translates state, COM outage and missing file");
                        recordingView.RecordingRequested = true; form.ShowSession(recordingView);
                        Check(recording.Text == language.T("recording_stop") && recordingStatus.Text.Contains(language.T("recording_starting")), "Pending recording updates translated button and starting state");
                        recordingView.Recording = true; recordingView.FilePath = @"C:\Recorded sensor sessions\2026-12-14_12-34-56.csv";
                        form.ShowSession(recordingView);
                        Check(recordingStatus.Text.Contains(language.T("recording_active")) && recordingStatus.Text.Contains(recordingView.FilePath), "Active recording summary translates state and preserves raw file path");
                        Interlocked.Exchange(ref comState, new ComRecordingState(true, false));
                        Wait(() => { form.ShowSession(recordingView); return recordingStatus.Text.Contains(language.T("com_available")); });
                        Check(recordingStatus.Text.Contains(language.T("recording_active")), "COM availability changes retain translated active recording state");
                        Interlocked.Exchange(ref comState, new ComRecordingState(true, true, "translated-pending.csv"));
                        Wait(() => { Application.DoEvents(); return recordingStatus.Text.Contains(language.T("recording_zeroing")); });
                        Check(recording.Text == language.T("recording_start") && !recording.Enabled, "Waiting for COM zeroing keeps recording stopped before an ESP session is ready");
                        form.Size = form.MinimumSize; form.PerformLayout();
                        Check(recordingStatus.Height >= recordingStatus.GetPreferredSize(new Size(recordingStatus.MaximumSize.Width, 0)).Height && recordingStatus.Right < form.ClientSize.Width, "Long translated automatic-zeroing state wraps without clipping at minimum window size");
                        using (var bitmap = new Bitmap(form.Width, form.Height)) {
                            form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                            string directory = Path.Combine(root, "screenshots"); Directory.CreateDirectory(directory);
                            bitmap.Save(Path.Combine(directory, "accelerometer-pending-zeroing-" + form.Width + ".png"));
                        }
                        Interlocked.Exchange(ref comState, new ComRecordingState(true, false));
                        Wait(() => { Application.DoEvents(); return recordingStatus.Text.Contains(language.T("recording_idle")); });
                        form.ShowSession(null);
                        Check(!Descendants(form).Any(c => c.Name == "logFile" || c.Name == "espPort" || c.Name == "firmwareOutput"), "Main window contains charts without firmware controls or log path");
                        var toolsMenu = form.MainMenuStrip.Items.Cast<ToolStripMenuItem>().Single(c => c.Name == "toolsMenu");
                        toolsMenu.DropDownItems.Cast<ToolStripMenuItem>().Single(c => c.Name == "firmwareMenu").PerformClick();
                        var dialog = form.OwnedForms.Single(c => c.Name == "accelerometerFirmware");
                        Check(dialog.Visible && Descendants(dialog).Any(c => c.Name == "espPort"), "Tools / Firmware opens a separate window with COM controls");
                        Check(toolsMenu.Text == language.T("menu_tools") && toolsMenu.DropDownItems[0].Text == language.T("menu_firmware") && dialog.Text == language.T("menu_firmware"), "Menu and firmware window title read edited Language.ini values");
                        var captionKeys = new Dictionary<string, string> { { "espPortCaption", "port" }, { "refreshPorts", "refresh_ports" }, { "connect", "connect" }, { "uploadFirmware", "firmware_upload" }, { "arduinoCliCaption", "cli" }, { "boardFqbnCaption", "board" } };
                        foreach (var caption in captionKeys) Check(Descendants(dialog).Single(c => c.Name == caption.Key).Text == language.T(caption.Value), "Firmware control reads edited language key: " + caption.Key);
                        foreach (Size dialogSize in new[] { new Size(1000, 560), dialog.MinimumSize }) {
                            dialog.Size = dialogSize; dialog.PerformLayout(); Application.DoEvents();
                            var statusLabel = Descendants(dialog).OfType<Label>().Single(c => c.Name == "firmwareStatus");
                            var view = new SessionView { Samples = new Sample[0], Error = new AcquisitionException("log_write_failed", new IOException("External USB detail 42. " + string.Join(" ", Enumerable.Repeat("Long device diagnostic", 12)))) };
                            form.ShowSession(view); dialog.PerformLayout();
                            Check(statusLabel.Text.StartsWith("Translated recording failure") && statusLabel.Text.Contains("External USB detail 42"), "Firmware status localizes live errors and preserves external details");
                            Check(statusLabel.Height >= statusLabel.GetPreferredSize(new Size(statusLabel.MaximumSize.Width, 0)).Height, "Long firmware status wraps vertically without clipping");
                            foreach (Control control in Descendants(dialog).Where(c => captionKeys.ContainsKey(c.Name))) {
                                Check(control.Right <= control.Parent.ClientSize.Width && control.Bottom <= control.Parent.ClientSize.Height, "Long firmware captions fit their flow layout: " + control.Name);
                                Check(control.Width >= control.PreferredSize.Width, "Long firmware captions are not truncated: " + control.Name);
                                Point position = dialog.PointToClient(control.PointToScreen(Point.Empty));
                                Check(position.X + control.Width <= dialog.ClientSize.Width && position.Y + control.Height <= dialog.ClientSize.Height, "Long firmware controls remain inside the dialog viewport: " + control.Name);
                            }
                            var output = Descendants(dialog).OfType<TextBox>().Single(c => c.Name == "firmwareOutput");
                            Check(output.Height > 80 && output.Width > 500, "Firmware output retains usable space with longer labels and status");
                            Check(dialog.PointToClient(output.PointToScreen(new Point(output.Width, output.Height))).X <= dialog.ClientSize.Width, "Firmware output remains inside the dialog viewport");
                            using (var bitmap = new Bitmap(dialog.Width, dialog.Height)) {
                                dialog.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                                string directory = Path.Combine(root, "screenshots"); Directory.CreateDirectory(directory);
                                bitmap.Save(Path.Combine(directory, "firmware-" + dialogSize.Width + ".png"));
                            }
                        }
                        form.ShowSession(null);
                        dialog.Close(); Application.DoEvents();
                        Check(!dialog.Visible && !dialog.IsDisposed, "Firmware dialog can close independently of acquisition");
                        toolsMenu.DropDownItems.Cast<ToolStripMenuItem>().Single(c => c.Name == "firmwareMenu").PerformClick();
                        Check(form.OwnedForms.Single(c => c.Name == "accelerometerFirmware") == dialog, "Reopening firmware reuses one window");
                        var charts = Descendants(form).OfType<Chart>().ToArray(); Check(charts.Length == 4 && charts.All(c => c.Series.Count == 14 && c.Series.All(s => !s.Name.StartsWith("zeroing_"))), "Four separate three-axis charts with threshold lines and no offset lines");
                        var sensorGrid = Descendants(form).OfType<TableLayoutPanel>().Single(c => c.Name == "sensorCharts");
                        Check(sensorGrid.GetControlFromPosition(0, 1).Name == "sensor3" && sensorGrid.GetControlFromPosition(1, 1).Name == "sensor2", "Rear charts place HL at bottom left and HR at bottom right");
                        Check(charts.All(c => c.ChartAreas[0].AxisY.LabelAutoFitMinFontSize >= 8 && c.ChartAreas[0].AxisY.IntervalAutoMode == IntervalAutoMode.VariableCount), "Minimum-size charts adapt tick density while retaining readable labels");
                        Check(charts[0].Titles["sensorTitle"].Text == language.F("sensor_chart_title", "sensor", language.AxisName(new Settings(root).ChartAxes[0]), "unit", language.T("acceleration_unit")) && charts[0].Series[0].LegendText == "Translated horizontal X axis", "Translated title format, sensor, units and legend update the compact header");
                        int[] portChartAxes = new Settings(root).ChartAxes;
                        string[] portSensorKeys = { "sensor_vl", "sensor_vr", "sensor_hr", "sensor_hl" };
                        for (int port = 0; port < portChartAxes.Length; port++)
                            Check(charts[port].Titles["sensorTitle"].Text == language.F("sensor_chart_title", "sensor", language.AxisName(portChartAxes[port]), "unit", language.T("acceleration_unit")), "Localized chart title follows its assigned COM axis: " + (port + 1));
                        var chartMode = Descendants(form).Single(c => c.Name == "chartMode");
                        var accelerationMode = Descendants(form).OfType<RadioButton>().Single(c => c.Name == "accelerationMode");
                        var angleMode = Descendants(form).OfType<RadioButton>().Single(c => c.Name == "angleMode");
                        Check(chartMode.Text == language.T("chart_type") && accelerationMode.Text == language.T("acceleration") && angleMode.Text == language.T("angles"), "Chart mode group and radio labels read translated language values");
                        Check(charts.All(c => c.ChartAreas[0].AxisY.Title == language.T("acceleration_unit_symbol")), "Acceleration charts show localized units on the Y axis");
                        angleMode.PerformClick();
                        Check(charts.All(c => c.ChartAreas[0].AxisY.Minimum == -180 && c.ChartAreas[0].AxisY.Maximum == 180 && c.ChartAreas[0].AxisY.Interval == 60 &&
                            c.ChartAreas[0].AxisX.Minimum == -10 && c.ChartAreas[0].AxisX.Maximum == 0), "Offline angle charts retain time axes and a fixed -180 to 180 degree value range");
                        accelerationMode.PerformClick();
                        Check(charts.All(c => c.ChartAreas[0].AxisY.Minimum > -180 && c.ChartAreas[0].AxisY.Maximum < 180), "Acceleration charts return to automatic value-axis scaling");
                        var slider = Descendants(form).OfType<TrackBar>().Single(c => c.Name == "timeWindow");
                        Check(slider.Minimum == 1 && slider.Maximum == 60 && slider.Value == 10, "Time slider contract and default");
                        form.MainMenuStrip.Items.Cast<ToolStripMenuItem>().Single(c => c.Name == "fileMenu").DropDownItems.Cast<ToolStripMenuItem>().Single(c => c.Name == "settingsMenu").PerformClick();
                        var settingsDialog = form.OwnedForms.Single(c => c.Name == "accelerometerSettings");
                        Check(!Descendants(form).Any(c => c.Name == "max" || c.Name == "maxmax"), "Threshold fields moved out of the main window");
                        var max = Descendants(settingsDialog).OfType<NumericUpDown>().Single(c => c.Name == "max");
                        var maxmax = Descendants(settingsDialog).OfType<NumericUpDown>().Single(c => c.Name == "maxmax");
                        Check(Descendants(settingsDialog).Single(c => c.Name == "maxCaption").Text == language.T("max") && Descendants(settingsDialog).Single(c => c.Name == "maxmaxCaption").Text == language.T("maxmax"), "Threshold captions read edited Language.ini values");
                        Check(max.Value == 10 && maxmax.Value == 20, "Threshold fields load default configuration");
                        Action checkThresholdLines = () => {
                            string[] names = { "threshold_max_positive", "threshold_max_negative", "threshold_maxmax_positive", "threshold_maxmax_negative" };
                            double[] levels = { (double)max.Value, -(double)max.Value, (double)maxmax.Value, -(double)maxmax.Value };
                            foreach (Chart chart in charts) for (int i = 0; i < names.Length; i++) {
                                Series line = chart.Series[names[i]];
                                Check(line.Color == (i < 2 ? Color.Yellow : Color.Red) && !line.IsVisibleInLegend && line.BorderDashStyle == ChartDashStyle.Dash && line.BorderWidth == 1, "Positive and negative thresholds share the required color and thin dashed style");
                                Check(line.Points.Count == 2 && line.Points[0].XValue == -slider.Value && line.Points[1].XValue == 0 && line.Points.All(p => p.YValues[0] == levels[i]), "Threshold lines span the visible time window at configured signed values");
                            }
                        };
                        checkThresholdLines();
                        var baseline = Enumerable.Range(0, 4).SelectMany(sensor => new[] {
                            MakeSample(sensor, (uint)sensor, 0, 0), MakeSample(sensor, (uint)sensor + 4, 2000000, 0)
                        }).ToArray();
                        form.ShowSamples(baseline.Where(sample => sample.EspUs == 0).ToArray());
                        Check(charts.All(c => c.Series.Take(3).All(s => s.Points.Count == 0)), "Startup hides acceleration until a zero point is available");
                        form.ShowSamples(baseline);
                        Check(charts.All(c => c.Series.Take(3).All(s => s.Points.Any(p => !p.IsEmpty) && s.Points.All(p => p.IsEmpty || Math.Abs(p.YValues[0]) < 0.000001))), "Startup automatically zeroes every acceleration axis without clicking Zeroing");
                        var thresholdSamples = Enumerable.Range(0, 4).Select(i => MakeSample(i, (uint)i, 3000001, 0)).ToArray();
                        thresholdSamples[0].Values[0] = 10;
                        thresholdSamples[1].Values[1] = -11;
                        thresholdSamples[2].Values[2] = 21 + 9.80665f;
                        thresholdSamples[3].Values[0] = -20;
                        form.ShowSamples(thresholdSamples);
                        Color[] expected = { Color.White, Color.Yellow, Color.Orange, Color.Yellow };
                        Check(charts.Select(c => c.BackColor).SequenceEqual(expected), "Independent chart alerts use absolute X/Y/Z values, strict thresholds and orange priority");
                        Check(charts.Select(c => c.ChartAreas[0].BackColor).SequenceEqual(expected), "Plot background matches chart alert color");
                        form.Size = form.MinimumSize; form.PerformLayout();
                        using (var bitmap = new Bitmap(form.Width, form.Height)) {
                            form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                            string directory = Path.Combine(root, "screenshots"); Directory.CreateDirectory(directory);
                            bitmap.Save(Path.Combine(directory, "accelerometer-alerts-" + form.Width + ".png"));
                            foreach (Chart chart in charts) {
                                Point pixel = chart.PointToScreen(new Point(8, chart.Height - 8));
                                Color rendered = bitmap.GetPixel(pixel.X - form.Left, pixel.Y - form.Top);
                                Check(rendered.ToArgb() == chart.BackColor.ToArgb(), "Chart alert background renders in its assigned color");
                                if (chart.BackColor == Color.Yellow) {
                                    Point edge = chart.PointToScreen(new Point((int)chart.ChartAreas[0].AxisX.ValueToPixelPosition(-slider.Value * 0.37), (int)chart.ChartAreas[0].AxisY.ValueToPixelPosition((double)max.Value)));
                                    bool contrast = Enumerable.Range(-8, 17).SelectMany(dx => Enumerable.Range(-3, 7).Select(dy => bitmap.GetPixel(edge.X - form.Left + dx, edge.Y - form.Top + dy))).Any(color => color.R < 230 && color.G < 230);
                                    Check(contrast, "Yellow threshold retains a visible dark edge against yellow chart alerts");
                                }
                            }
                        }
                        form.ShowSamples(thresholdSamples.Concat(Enumerable.Range(0, 4).Select(i => MakeSample(i, (uint)i + 4, 4000001, 0))).ToArray());
                        Check(charts.All(c => c.BackColor == Color.White), "Newest sample clears alerts while older exceedances remain in chart history");
                        form.ShowSamples(thresholdSamples);
                        maxmax.Value = 30; max.Value = 15;
                        checkThresholdLines();
                        Check(charts[1].BackColor == Color.White && charts[2].BackColor == Color.Yellow, "Threshold edits immediately update chart colors");
                        Check(new Settings(root).Max == 15 && new Settings(root).MaxMax == 30, "UI threshold edits are persisted immediately");
                        using (var reloaded = new MainForm(new Settings(root), language, port => new FakeEsp(), () => new ComRecordingState(), () => null)) {
                            reloaded.MainMenuStrip.Items.Cast<ToolStripMenuItem>().Single(c => c.Name == "fileMenu").DropDownItems.Cast<ToolStripMenuItem>().Single(c => c.Name == "settingsMenu").PerformClick();
                            var reloadedDialog = reloaded.OwnedForms.Single(c => c.Name == "accelerometerSettings");
                            Check(Descendants(reloadedDialog).OfType<NumericUpDown>().Single(c => c.Name == "max").Value == 15 && Descendants(reloadedDialog).OfType<NumericUpDown>().Single(c => c.Name == "maxmax").Value == 30, "Newly opened threshold controls load persisted edits");
                        }
                        max.Value = 10; maxmax.Value = 20;
                        form.ShowSamples(new Sample[0]);
                        Check(charts.All(c => c.BackColor == Color.White), "Empty charts reset alert backgrounds");
                        Sample[] samples = Enumerable.Range(0, 1000).Select(i => MakeSample(i % 4, (uint)i, (ulong)i * 5000 + 1, (float)Math.Sin(i / 10.0))).ToArray();
                        foreach (Sample sample in samples) {
                            sample.Angles[0] = 40 + sample.Sensor;
                            sample.Angles[1] = -20 - sample.Sensor;
                            sample.Angles[2] = 30 + sample.Sensor;
                        }
                        foreach (int seconds in new[] { 1, 10, 60 }) {
                            slider.Value = seconds; form.ShowSamples(samples);
                            checkThresholdLines();
                            Check(charts.All(c => c.ChartAreas[0].AxisX.Minimum == -seconds && c.ChartAreas[0].AxisX.Maximum == 0), "Slider changes all charts");
                        }
                        var zeroing = Descendants(form).OfType<Button>().Single(c => c.Name == "zeroing");
                        var filteredValues = Descendants(form).OfType<CheckBox>().Single(c => c.Name == "useFilteredValues");
                        Check(zeroing.Text == language.T("zeroing"), "Zeroing button reads edited Language.ini value");
                        Check(filteredValues.Text == language.T("use_filtered"), "Filtered-values checkbox reads edited Language.ini value");
                        slider.Value = 1; form.ShowSamples(samples);
                        Check(zeroing.Enabled, "Zeroing available after two seconds even with a one-second chart window");
                        double[][] means = ChartData.ZeroingMeans(samples);
                        zeroing.PerformClick();
                        checkThresholdLines();
                        Check(charts.All(c => c.BackColor == Color.White), "Thresholds use zeroed actual values rather than raw gravity or mean references");
                        for (int sensor = 0; sensor < 4; sensor++) for (int axis = 0; axis < 3; axis++) {
                            PlotPoint[] raw = ChartData.Reduce(samples, sensor, axis, samples.Max(s => s.EspUs), slider.Value, Math.Max(100, charts[sensor].Width));
                            Check(charts[sensor].Series[axis].Points.Select(p => p.YValues[0]).SequenceEqual(raw.Select(p => p.Y - means[sensor][axis])), "Chart subtracts offset from each actual axis value");
                        }
                        angleMode.PerformClick();
                        Check(!filteredValues.Enabled && charts.All(c => c.BackColor == Color.White && c.Series.Skip(3).All(s => s.Points.Count == 0)), "Angle view disables acceleration filtering and hides acceleration thresholds");
                        Check(charts.All(c => c.ChartAreas[0].AxisY.Title == language.T("angle_unit_symbol")) && charts[0].Titles["sensorTitle"].Text == language.F("sensor_chart_title", "sensor", language.AxisName(new Settings(root).ChartAxes[0]), "unit", language.T("angle_unit")), "Angle charts show localized units on the Y axis and in the title");
                        for (int port = 0; port < portChartAxes.Length; port++)
                            Check(charts[port].Titles["sensorTitle"].Text == language.F("sensor_chart_title", "sensor", language.AxisName(portChartAxes[port]), "unit", language.T("angle_unit")), "Dynamic angle title follows its assigned COM axis: " + (port + 1));
                        for (int sensor = 0; sensor < 4; sensor++) for (int axis = 0; axis < 3; axis++) {
                            PlotPoint[] rawAngles = ChartData.Reduce(samples, sensor, axis, samples.Max(s => s.EspUs), slider.Value, Math.Max(100, charts[sensor].Width), true, true);
                            Check(rawAngles.Length > 0 && charts[sensor].Series[axis].Points.Select(p => p.YValues[0]).SequenceEqual(rawAngles.Select(p => p.Y)), "Angle chart displays raw angles without acceleration zeroing or filtering");
                        }
                        Size angleRenderSize = form.Size;
                        foreach (Size size in new[] { new Size(1360, 960), form.MinimumSize }) {
                            form.Size = size; form.PerformLayout(); Application.DoEvents(); form.ShowSamples(samples);
                            Check(charts.All(c => c.ChartAreas[0].AxisY.Title == language.T("angle_unit_symbol") && c.Series.Take(3).All(s => s.Points.Any(p => !p.IsEmpty))), "Localized angle units and data render at both window sizes");
                            using (var bitmap = new Bitmap(form.Width, form.Height)) {
                                form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                                string directory = Path.Combine(root, "screenshots"); Directory.CreateDirectory(directory);
                                bitmap.Save(Path.Combine(directory, "accelerometer-angle-" + size.Width + ".png"));
                            }
                        }
                        form.Size = angleRenderSize; form.PerformLayout(); Application.DoEvents(); form.ShowSamples(samples);
                        accelerationMode.PerformClick();
                        Check(filteredValues.Enabled && charts.All(c => c.Series.Skip(3).Take(4).All(s => s.Points.Count == 2)), "Returning to acceleration view restores its threshold lines and filter control");
                        var before = charts[0].Series[0].Points.Select(p => p.YValues[0]).ToArray();
                        zeroing.PerformClick();
                        Check(charts[0].Series[0].Points.Select(p => p.YValues[0]).SequenceEqual(before), "Repeated zeroing uses raw history without accumulating offsets");
                        Sample[] shifted = samples.Select(s => MakeSample(s.Sensor, s.Index, s.EspUs, s.Values[0] + 5)).ToArray();
                        form.ShowSamples(shifted);
                        Check(charts[0].Series[0].Points.Select(p => p.YValues[0]).Zip(before, (actual, previous) => Math.Abs(actual - previous - 5) < 0.000001).All(equal => equal), "Stored offset persists when new samples arrive");
                        zeroing.PerformClick();
                        Check(charts[0].Series[0].Points.Select(p => p.YValues[0]).Zip(before, (actual, previous) => Math.Abs(actual - previous) < 0.000001).All(equal => equal), "Zeroing again replaces offset with mean of changed raw samples");
                        form.ShowSamples(samples); zeroing.PerformClick();
                        foreach (Size size in new[] { new Size(1360, 960), form.MinimumSize }) {
                            form.Size = size; Application.DoEvents(); form.ShowSamples(samples);
                            var view = new SessionView { Device = new DeviceInfo { SensorMask = 15, Rate = 200 }, Samples = samples, Running = true, Streaming = true, Synchronized = true, Received = 1234567, Missing = 42, DeviceDropped = 17, Rejected = 3, Overruns = 2, RoundTripMs = 1.25, RecordingRequested = true, Recording = true, FilePath = recordingView.FilePath };
                            form.ShowSession(view); form.PerformLayout();
                            foreach (Control control in Descendants(form).Where(c => c.Name == "maxCaption" || c.Name == "maxmaxCaption" || c.Name == "max" || c.Name == "maxmax" || c.Name == "useFilteredValues" || c.Name == "chartMode" || c.Name == "accelerationMode" || c.Name == "angleMode")) {
                                Check(control.Width >= control.PreferredSize.Width && control.Right <= control.Parent.ClientSize.Width && control.Bottom <= control.Parent.ClientSize.Height, "Long translated threshold label and field fit toolbar: " + control.Name);
                                Point position = form.PointToClient(control.PointToScreen(Point.Empty));
                                Check(position.X + control.Width <= form.ClientSize.Width && position.Y + control.Height <= form.ClientSize.Height, "Threshold label and field stay inside main window: " + control.Name);
                            }
                            Check(zeroing.Width >= zeroing.PreferredSize.Width && zeroing.Right <= zeroing.Parent.ClientSize.Width && zeroing.Bottom <= zeroing.Parent.ClientSize.Height, "Long translated zeroing button fits the wrapping toolbar");
                            Point zeroingPosition = form.PointToClient(zeroing.PointToScreen(Point.Empty));
                            Check(zeroingPosition.X + zeroing.Width <= form.ClientSize.Width && zeroingPosition.Y + zeroing.Height <= form.ClientSize.Height, "Translated zeroing button remains inside the main window");
                            Point recordingPosition = form.PointToClient(recording.PointToScreen(Point.Empty));
                            Check(recording.Width >= recording.PreferredSize.Width && recording.Right <= recording.Parent.ClientSize.Width && recording.Bottom <= recording.Parent.ClientSize.Height && recordingPosition.X + recording.Width <= form.ClientSize.Width && recordingPosition.Y + recording.Height <= form.ClientSize.Height, "Long translated recording button fits the wrapping toolbar");
                            var statistics = Descendants(form).OfType<Label>().Single(c => c.Name == "statistics");
                            var status = Descendants(form).OfType<Label>().Single(c => c.Name == "connectionStatus");
                            Check(statistics.Text.Contains(language.T("sensor_vl")) && statistics.Text.Contains("1234567") && statistics.Text.Contains(1.25.ToString("F2")), "Live statistics use localized sensor names and preserve numeric data");
                            for (int port = 1; port < portChartAxes.Length; port++)
                                Check(statistics.Text.IndexOf(language.T(portSensorKeys[port - 1]), StringComparison.Ordinal) < statistics.Text.IndexOf(language.T(portSensorKeys[port]), StringComparison.Ordinal), "Live sensor summary follows localized C# port order: " + (port + 1));
                            Check(status.Text == language.T("receiving") && Descendants(dialog).OfType<Button>().Single(c => c.Name == "connect").Text == language.T("disconnect"), "Live connection state uses edited language keys");
                            foreach (var label in new[] { status, statistics, recordingStatus }) {
                                Check(label.Right < form.ClientSize.Width && label.Width <= label.MaximumSize.Width, "Live text wraps to the current viewport: " + label.Name + " " + label.Bounds + " limit=" + label.MaximumSize + " client=" + form.ClientSize);
                                Check(label.Height >= label.GetPreferredSize(new Size(label.MaximumSize.Width, 0)).Height, "Multiline status and statistics are not vertically clipped");
                            }
                            Check(charts.All(c => c.Titles["sensorTitle"].Text.Contains(language.T("acceleration_unit")) && c.Titles.Count == 1), "Acceleration units share the sensor title without a separate caption row");
                            using (var bitmap = new Bitmap(form.Width, form.Height)) {
                                form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                                string directory = Path.Combine(root, "screenshots"); Directory.CreateDirectory(directory);
                                bitmap.Save(Path.Combine(directory, "accelerometer-" + size.Width + ".png"));
                            }
                            Check(charts.All(c => c.Width > 200 && c.Height > 100), "Charts render at regular and minimum size");
                            view.Error = new AcquisitionException("log_write_failed", new IOException("External USB detail 42. " + string.Join(" ", Enumerable.Repeat("Long device diagnostic", 12))));
                            form.ShowSession(view); form.PerformLayout();
                            Check(status.Text.StartsWith("Translated recording failure") && status.Text.Contains("External USB detail 42"), "Live application errors localize while preserving external diagnostics");
                            Check(status.Right < form.ClientSize.Width && status.Height >= status.GetPreferredSize(new Size(status.MaximumSize.Width, 0)).Height, "Long live errors wrap without clipping");
                            using (var bitmap = new Bitmap(form.Width, form.Height)) {
                                form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                                bitmap.Save(Path.Combine(root, "screenshots", "accelerometer-error-" + size.Width + ".png"));
                            }
                        }
                        form.ShowSession(null);
                        string trace = Path.Combine(root, "ui-firmware-trace.txt");
                        Environment.SetEnvironmentVariable("ACCELEROMETER_FAKE_CLI_TRACE", trace);
                        Environment.SetEnvironmentVariable("ACCELEROMETER_FAKE_CLI_DELAY_UPLOAD", "1");
                        try {
                            var ports = Descendants(dialog).OfType<ComboBox>().Single(c => c.Name == "espPort"); ports.Items.Add("COM999"); ports.SelectedItem = "COM999";
                            Descendants(dialog).OfType<TextBox>().Single(c => c.Name == "arduinoCli").Text = System.Reflection.Assembly.GetExecutingAssembly().Location;
                            Descendants(dialog).OfType<Button>().Single(c => c.Name == "uploadFirmware").PerformClick();
                            var status = Descendants(form).OfType<Label>().Single(c => c.Name == "connectionStatus");
                            Wait(() => { Application.DoEvents(); return status.Text == language.T("firmware_uploading"); });
                            Check(Descendants(dialog).OfType<Label>().Single(c => c.Name == "firmwareStatus").Text == language.T("firmware_uploading"), "Both windows display the translated uploading stage while fake CLI runs");
                            Wait(() => { Application.DoEvents(); return status.Text == language.T("firmware_complete"); });
                            Thread.Sleep(150); Application.DoEvents();
                            Check(status.Text == language.T("firmware_complete"), "Buffered firmware stages never overwrite final completion");
                            Check(Descendants(dialog).OfType<TextBox>().Single(c => c.Name == "firmwareOutput").Text.Contains(language.T("firmware_uploading")), "Translated firmware stages remain in tool output");
                            Environment.SetEnvironmentVariable("ACCELEROMETER_FAKE_CLI_FAIL", "1");
                            if (!ports.Items.Contains("COM999")) ports.Items.Add("COM999"); ports.SelectedItem = "COM999";
                            Descendants(dialog).OfType<Button>().Single(c => c.Name == "uploadFirmware").PerformClick();
                            Wait(() => { Application.DoEvents(); return status.Text == language.T("firmware_failed"); });
                            Thread.Sleep(150); Application.DoEvents();
                            Check(status.Text == language.T("firmware_failed"), "Buffered compile stage never overwrites final failure");
                            Environment.SetEnvironmentVariable("ACCELEROMETER_FAKE_CLI_FAIL", null);
                            Descendants(dialog).OfType<Button>().Single(c => c.Name == "uploadFirmware").PerformClick();
                            Wait(() => { Application.DoEvents(); return status.Text == language.T("firmware_uploading"); });
                            dialog.Close();
                            Wait(() => { Application.DoEvents(); return !dialog.Visible; });
                            Check(!dialog.IsDisposed && !form.IsDisposed && dialog.Enabled, "Closing firmware dialog cancels upload while leaving the main window usable");
                            Check(status.Text == language.T("firmware_cancelled"), "Cancelled firmware operation uses catalog status text");
                            toolsMenu.DropDownItems.Cast<ToolStripMenuItem>().Single(c => c.Name == "firmwareMenu").PerformClick();
                            if (!ports.Items.Contains("COM999")) ports.Items.Add("COM999"); ports.SelectedItem = "COM999";
                            Descendants(dialog).OfType<Button>().Single(c => c.Name == "uploadFirmware").PerformClick();
                            Wait(() => { Application.DoEvents(); return status.Text == language.T("firmware_uploading"); });
                            form.Close();
                            Wait(() => { Application.DoEvents(); return form.IsDisposed; });
                            Check(form.IsDisposed, "Closing during upload cancels and awaits the complete UI workflow before disposal");
                        }
                        catch (Exception error) { Console.Error.WriteLine("Firmware UI check failed: " + error); throw; }
                        finally { Environment.SetEnvironmentVariable("ACCELEROMETER_FAKE_CLI_TRACE", null); Environment.SetEnvironmentVariable("ACCELEROMETER_FAKE_CLI_DELAY_UPLOAD", null); Environment.SetEnvironmentVariable("ACCELEROMETER_FAKE_CLI_FAIL", null); }
                    }
                    catch (Exception error) { failure = error; }
                    finally { if (!form.IsDisposed) form.Close(); }
                }));
                Application.Run(form);
                if (failure != null) throw failure;
            }
        }
        static void AutomaticConnection(string root)
        {
            var settings = new Settings(root);
            string original = File.ReadAllText(Path.Combine(root, "INI", "Accelerometer.ini"));
            settings.SavePort("COM998");
            Check(new Settings(root).Port == "COM998", "Last opened COM port survives a settings reload");
            Check(File.ReadAllText(Path.Combine(root, "INI", "Accelerometer.ini")).Replace("port = COM998", "port =") == original, "Saving COM port preserves other configuration and comments");
            var attempts = new List<string>(); FakeEsp esp = null;
            ComRecordingState comState = new ComRecordingState();
            using (var form = new MainForm(new Settings(root), new Language(root), port => { attempts.Add(port); esp = new FakeEsp(); return esp; }, () => Interlocked.CompareExchange(ref comState, null, null), () => null)) {
                Exception failure = null;
                form.StartPosition = FormStartPosition.Manual; form.Location = new Point(-30000, -30000); form.Opacity = 0;
                form.Shown += (sender, shown) => form.BeginInvoke(new Action(() => {
                    try {
                        Wait(() => { Application.DoEvents(); return esp.Starts == 1; });
                        var sessionField = typeof(MainForm).GetField("session", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                        var recording = Descendants(form).OfType<Button>().Single(c => c.Name == "recording");
                        Wait(() => { Application.DoEvents(); return recording.Enabled; });
                        foreach (Size size in new[] { new Size(1360, 960), form.MinimumSize }) {
                            form.Size = size; form.PerformLayout(); Application.DoEvents();
                            foreach (Chart sensorChart in Descendants(form).OfType<Chart>()) {
                                var title = sensorChart.Titles["sensorTitle"].Position;
                                var legend = sensorChart.Legends["axes"].Position;
                                Check(Math.Abs(title.Y - legend.Y) < 0.001 && title.X + title.Width <= legend.X + 0.001, "Default sensor title, unit and legend share one row without overlap at both window sizes");
                            }
                            using (var bitmap = new Bitmap(form.Width, form.Height)) {
                                form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                                string directory = Path.Combine(root, "screenshots"); Directory.CreateDirectory(directory);
                                bitmap.Save(Path.Combine(directory, "accelerometer-default-" + size.Width + ".png"));
                            }
                        }
                        Check(!((Session)sessionField.GetValue(form)).Snapshot().RecordingRequested, "Startup connection leaves recording stopped");
                        Wait(() => { Application.DoEvents(); return Descendants(form).OfType<Chart>().Single(c => c.Name == "sensor0").Series[0].Points.Any(p => !p.IsEmpty); });
                        recording.PerformClick(); Wait(() => { Application.DoEvents(); return ((Session)sessionField.GetValue(form)).Snapshot().Recording; });
                        Check(Math.Abs(Descendants(form).OfType<Chart>().Single(c => c.Name == "sensor0").Series[0].Points.Where(p => !p.IsEmpty).Last().YValues[0]) < 0.000001, "Manual UI recording preserves the automatically established zero point");
                        Check(recording.Text == new Language(root).T("recording_stop"), "Recording button offers stop while recording");
                        recording.PerformClick(); Wait(() => { Application.DoEvents(); return !((Session)sessionField.GetValue(form)).Snapshot().Recording; });
                        Check(attempts.SequenceEqual(new[] { "COM998" }), "Startup automatically connects to saved port through simulated transport");
                        var timer = (System.Windows.Forms.Timer)typeof(MainForm).GetField("reconnectTimer", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(form);
                        Check(timer.Enabled && timer.Interval == 10000, "Automatic retry timer runs every ten seconds");
                        Action tick = () => typeof(System.Windows.Forms.Timer).GetMethod("OnTick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(timer, new object[] { EventArgs.Empty });
                        tick(); Check(attempts.Count == 1, "Retry leaves a running connection intact");
                        var zeroing = Descendants(form).OfType<Button>().Single(c => c.Name == "zeroing");
                        Wait(() => { Application.DoEvents(); return zeroing.Enabled; });
                        zeroing.PerformClick();
                        var chart = Descendants(form).OfType<Chart>().Single(c => c.Name == "sensor0");
                        Check(chart.Series[0].Points.All(p => p.IsEmpty || Math.Abs(p.YValues[0]) < 0.000001), "Live fake sensor values are zeroed");
                        esp.Boot++; esp.Hello();
                        Wait(() => !((Session)sessionField.GetValue(form)).Snapshot().Running);
                        tick(); Wait(() => { Application.DoEvents(); return esp.Starts == 1; });
                        Check(attempts.SequenceEqual(new[] { "COM998", "COM998" }), "Retry reconnects saved port after simulated device restart");
                        Wait(() => { Application.DoEvents(); return chart.Series[0].Points.Any(p => !p.IsEmpty); });
                        Check(chart.Series[0].Points.Where(p => !p.IsEmpty).All(p => Math.Abs(p.YValues[0]) < 0.000001), "Reconnect automatically establishes a fresh zero point after device restart");
                        Interlocked.Exchange(ref comState, new ComRecordingState(true, true, "ui:first.csv"));
                        Wait(() => { Application.DoEvents(); return ((Session)sessionField.GetValue(form)).Snapshot().Recording; });
                        Check(Descendants(form).OfType<Chart>().All(c => c.Series.Take(3).All(s => Math.Abs(s.Points.Last(p => !p.IsEmpty).YValues[0]) < 0.000001)), "COM UI start automatically zeroes every axis of every sensor");
                        string firstAutoFile = ((Session)sessionField.GetValue(form)).Snapshot().FilePath;
                        esp.ValueOffset = 5;
                        Wait(() => { Application.DoEvents(); Sample[] data = ((Session)sessionField.GetValue(form)).Snapshot().Samples; return ChartData.ZeroingMeans(data)[0][0] == 6.25; });
                        Interlocked.Exchange(ref comState, new ComRecordingState(true, true, "ui:second.csv"));
                        Wait(() => { Application.DoEvents(); return Math.Abs(chart.Series[0].Points.Last(p => !p.IsEmpty).YValues[0]) < 0.000001; });
                        Check(chart.Series[0].Points.Last(p => !p.IsEmpty).YValues[0] == 0, "Next COM file replaces the previous offset using changed raw measurements");
                        Wait(() => { Application.DoEvents(); SessionView active = ((Session)sessionField.GetValue(form)).Snapshot(); return active.Recording && active.FilePath != firstAutoFile; });
                        SessionView secondAuto = ((Session)sessionField.GetValue(form)).Snapshot();
                        Wait(() => { Application.DoEvents(); return ((Session)sessionField.GetValue(form)).Snapshot().Received > secondAuto.Received + 8; });
                        Interlocked.Exchange(ref comState, new ComRecordingState(true, false));
                        Wait(() => { Application.DoEvents(); return !((Session)sessionField.GetValue(form)).Snapshot().Recording; });
                        string[][] correctedRows = File.ReadAllLines(secondAuto.FilePath).Skip(1).Select(line => line.Split(';')).ToArray();
                        Check(correctedRows.Length > 0 && correctedRows.All(row => row.Skip(17).Take(6).All(value => value != "" && Math.Abs(double.Parse(value, System.Globalization.CultureInfo.InvariantCulture)) < 0.000001)), "COM auto-zeroed recordings contain corrected XYZ from the first row");
                        Check(correctedRows.All(row => double.Parse(row[6], System.Globalization.CultureInfo.InvariantCulture) >= 6.25), "COM recording preserves raw measurements alongside zeroed values");
                        form.MainMenuStrip.Items.Cast<ToolStripMenuItem>().Single(c => c.Name == "toolsMenu").DropDownItems.Cast<ToolStripMenuItem>().Single(c => c.Name == "firmwareMenu").PerformClick();
                        var dialog = form.OwnedForms.Single(c => c.Name == "accelerometerFirmware");
                        var connect = Descendants(dialog).OfType<Button>().Single(c => c.Name == "connect");
                        connect.PerformClick(); Wait(() => { Application.DoEvents(); return connect.Enabled && esp.Stops == 1; });
                        var ports = Descendants(dialog).OfType<ComboBox>().Single(c => c.Name == "espPort"); ports.Items.Add("COM997"); ports.SelectedItem = "COM997";
                        Check(new Settings(root).Port == "COM998", "Selecting another port alone does not replace last opened port");
                        connect.PerformClick(); Wait(() => { Application.DoEvents(); return esp.Starts == 1; });
                        Check(new Settings(root).Port == "COM997" && attempts.Last() == "COM997", "Opening port in firmware dialog updates persistent automatic connection target");
                    }
                    catch (Exception error) { failure = error; }
                    finally { form.Close(); }
                }));
                Application.Run(form);
                if (failure != null) throw failure;
            }
            File.WriteAllText(Path.Combine(root, "INI", "Accelerometer.ini"), original);
        }
        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length > 0 && (args[0] == "compile" || args[0] == "upload") && Environment.GetEnvironmentVariable("ACCELEROMETER_FAKE_CLI_TRACE") != null) {
                File.AppendAllText(Environment.GetEnvironmentVariable("ACCELEROMETER_FAKE_CLI_TRACE"), string.Join("|", args) + "\n");
                if (args[0] == "upload" && Environment.GetEnvironmentVariable("ACCELEROMETER_FAKE_CLI_DELAY_UPLOAD") == "1") Thread.Sleep(600);
                return Environment.GetEnvironmentVariable("ACCELEROMETER_FAKE_CLI_FAIL") == "1" ? 2 : 0;
            }
            try
            {
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                Control.CheckForIllegalCrossThreadCalls = true;
                string root = Path.Combine(args[0], "Accelerometer", "Tests", "work", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(Path.Combine(root, "INI"));
                File.Copy(Path.Combine(args[0], "INI", "Language.ini"), Path.Combine(root, "INI", "Language.ini"));
                string firmware = Path.Combine(root, "Accelerometer", "Firmware");
                Directory.CreateDirectory(Path.Combine(firmware, "Accelerometer"));
                foreach (string resource in new[] { "Prepare-Firmware.ps1", "WebUi.html" })
                    File.Copy(Path.Combine(args[0], "Accelerometer", "Firmware", resource), Path.Combine(firmware, resource));
                File.WriteAllText(Path.Combine(root, "INI", "Accelerometer.ini"), Regex.Replace(File.ReadAllText(Path.Combine(args[0], "INI", "Accelerometer.ini")).Replace("sync_interval_s = 30", "sync_interval_s = 5"), @"(?m)^port[ \t]*=[^\r\n]*", "port ="));
                new Settings(root).SaveThresholds(10, 20);
                Framing(); Synchronization(); Logging(root); DualLogging(root); SessionZeroedLogging(root); Reduction(); Zeroing(); ThresholdSettings(root); EndToEnd(root); RecordingSynchronization(root); ComRecordingIpc(); ToolWorkflow(root); LanguageGuard(args[0], root); AutomaticConnection(root); Positions(root); PositionUi(root); Ui(root);
                Console.WriteLine("PASS: " + checks + " accelerometer checks; isolated data: " + root); return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
    }
}
