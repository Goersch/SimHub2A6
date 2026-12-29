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
            byte[] golden = Hex("41434334010944002a00000078563412020000000100c800404b4c00000000000000389b78620600020307000000000000002000bfff00010000003e000080be0000003f00004841000034c20000b4423c73db42");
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
                Check(sample.Values[0] == 32 * SampleBlock.RawScale && sample.Values[1] == -65 * SampleBlock.RawScale && sample.Values[2] == 256 * SampleBlock.RawScale, "Golden sensor axes");
                Check(sample.DynamicValues[0] == 0.125f && sample.DynamicValues[1] == -0.25f && sample.DynamicValues[2] == 0.5f, "Golden dynamic channels remain distinct from raw channels");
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
            byte[] invalidSensor = golden.Skip(12).Take(68).ToArray(); invalidSensor[28] = 4;
            Throws(() => SampleBlock.Read(new Packet { Payload = invalidSensor }), "samples_invalid");
            byte[] invalidValue = golden.Skip(12).Take(68).ToArray(); Array.Copy(BitConverter.GetBytes(float.NaN), 0, invalidValue, 44, 4);
            Throws(() => SampleBlock.Read(new Packet { Payload = invalidValue }), "samples_invalid");
            byte[] invalidAngle = golden.Skip(12).Take(68).ToArray(); Array.Copy(BitConverter.GetBytes(float.PositiveInfinity), 0, invalidAngle, 56, 4);
            Throws(() => SampleBlock.Read(new Packet { Payload = invalidAngle }), "samples_invalid");
            foreach (long utc in new[] { -1L, 0L, 253402300800000000L }) {
                byte[] invalidTime = golden.Skip(12).Take(68).ToArray(); Array.Copy(BitConverter.GetBytes(utc), 0, invalidTime, 20, 8);
                Throws(() => SampleBlock.Read(new Packet { Payload = invalidTime }), "samples_invalid");
            }
            byte[] unsynchronized = golden.Skip(12).Take(68).ToArray(); unsynchronized[29] = 0;
            Throws(() => SampleBlock.Read(new Packet { Payload = unsynchronized }), "samples_invalid");
            Array.Clear(unsynchronized, 20, 8);
            Check(!SampleBlock.Read(new Packet { Payload = unsynchronized }).Samples[0].Synchronized, "Unsynchronized samples require zero UTC");
            byte[] hello = Protocol.Payload(w => { w.Write(1u); w.Write((ushort)800); w.Write((ushort)32); w.Write((byte)15); w.Write((byte)4); w.Write((ushort)36); w.Write(0xAD340005u); w.Write((ushort)1000); w.Write((byte)1); w.Write((byte)1); w.Write(921600u); });
            DeviceInfo info = DeviceInfo.Read(hello);
            Check(info.Profile == 4 && info.ConfigurationId == 0xAD340005u && info.RecordIntervalSamples == 1000, "Gravity profile reports acquisition rate and decimation separately");
            Throws(() => DeviceInfo.Read(hello.Take(16).ToArray()), "profile_invalid");
            foreach (ushort invalid in new ushort[] { 0, 1001 }) {
                Array.Copy(BitConverter.GetBytes(invalid), 0, hello, 16, 2);
                Throws(() => DeviceInfo.Read(hello), "hello_invalid");
            }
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
            sample.DynamicValues[0] = value; sample.DynamicValues[1] = -value; sample.DynamicValues[2] = 9.80665f;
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
            string[] row = lines[1].Split(';'); Check(row.Length == 20 && row[5] == "VL" && row[6] == "1.234567" && row[9] == "1" && row[11] == "1" && row[12] == "3" && row[17] == "1.234567" && row[19] == "90", "CSV records raw acceleration, dynamic acceleration and angles without calibration fields");
            row = lines[2].Split(';'); Check(row[0] == "" && row[1] == "" && row[5] == "HL" && row[9] == "0" && row[10] == "1", "Unsynchronized timestamps remain empty; FIFO loss retained");
        }
        static void MultiSensorLogging(string root)
        {
            var block = new SampleBlock { BootId = 99, Samples = Enumerable.Range(0, 4).Select(i => MakeSample(i, (uint)i, 2000001, i + 1)).ToArray() };
            string path;
            using (var log = new CsvLog(root)) {
                path = log.FilePath; log.Add(block);
            }
            string[] lines = File.ReadAllLines(path);
            Check(lines.Length == 5 && lines[0].Split(';').SequenceEqual(new[] { "Timestamp", "TimestampUtc", "EspMicroseconds", "SampleIndex", "BootId", "Sensor", "X_m_s2", "Y_m_s2", "Z_m_s2", "ClockSynchronized", "FifoOverrun", "TimestampEstimated", "DroppedSamples", "BlockSequence", "X_dynamic_m_s2", "Y_dynamic_m_s2", "Z_dynamic_m_s2", "X_angle_deg", "Y_angle_deg", "Z_angle_deg" }), "CSV contains only raw, dynamic and angle columns");
            for (int sensor = 0; sensor < 4; sensor++) {
                string[] row = lines[1 + sensor].Split(';');
                for (int axis = 0; axis < 3; axis++) {
                    Check(row[6 + axis] == block.Samples[sensor].Values[axis].ToString("R", System.Globalization.CultureInfo.InvariantCulture), "Raw CSV axis retained");
                    Check(row[14 + axis] == block.Samples[sensor].DynamicValues[axis].ToString("R", System.Globalization.CultureInfo.InvariantCulture), "Dynamic CSV axis retained");
                    Check(row[17 + axis] == block.Samples[sensor].Angles[axis].ToString("R", System.Globalization.CultureInfo.InvariantCulture), "Angle CSV axis retained");
                }
            }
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
            var sparse = Enumerable.Range(0, 4).Select(i => MakeSample(0, (uint)i, 1 + (ulong)i * 1250000, i)).ToArray();
            foreach (Sample sample in sparse) sample.ExpectedPeriodUs = 1250000;
            Check(ChartData.Reduce(sparse, 0, 0, sparse.Last().EspUs, 10, 400).All(p => !p.Gap), "Configured slow USB output does not create false chart gaps");
            sparse.Last().EspUs += 5000000;
            Check(ChartData.Reduce(sparse, 0, 0, sparse.Last().EspUs, 10, 400).Any(p => p.Gap), "Missing decimated samples still break the chart");
            samples[7123].Flags |= 2;
            Check(ChartData.Reduce(samples, 0, 0, 60000000, 60, 400).Any(p => p.Gap), "FIFO overrun introduces visible chart gap");
        }
        static void ThresholdSettings(string root)
        {
            string path = Path.Combine(root, "INI", "Accelerometer.ini"), original = File.ReadAllText(path);
            Func<string, string> withoutThresholds = text => Regex.Replace(text, @"(?m)^(?:max|maxmax|threshold_unit)\s*=[^\r\n]*\r?\n?", "");
            string otherConfiguration = withoutThresholds(original);
            Func<string, string> fixture = entries => Regex.Replace(otherConfiguration, @"(?m)^\[ui\]\r?\n", match => match.Value + entries);
            try {
                File.WriteAllText(path, otherConfiguration);
                var defaults = new Settings(root);
                Check(defaults.Max == 10000 && defaults.MaxMax == 10000, "Absent legacy thresholds migrate to whole mm/s2 values capped at 10000");
                Check(withoutThresholds(File.ReadAllText(path)) == otherConfiguration, "Threshold migration preserves every other setting and comment");

                File.WriteAllText(path, fixture("max = 1.2345\nmaxmax = 2.3455\nthreshold_unit = m/s2\n"));
                var legacy = new Settings(root);
                Check(legacy.Max == 1235 && legacy.MaxMax == 2346, "Explicit metre thresholds convert to millimetres and round midpoint values away from zero");
                string migrated = File.ReadAllText(path);
                Check(Regex.IsMatch(migrated, @"(?m)^threshold_unit\s*=\s*mm/s2\s*$"), "Migration records the new threshold unit");
                var reloaded = new Settings(root);
                Check(reloaded.Max == 1235 && reloaded.MaxMax == 2346 && File.ReadAllText(path) == migrated, "Reloading migrated thresholds never scales or rewrites them again");

                File.WriteAllText(path, fixture("max = 1.25\nmaxmax = 2.5\n"));
                legacy = new Settings(root);
                Check(legacy.Max == 1250 && legacy.MaxMax == 2500, "An absent unit marker preserves the physical legacy limits after conversion");
                File.WriteAllText(path, fixture("max = 12.345\nmaxmax = 1000000\nthreshold_unit = m/s2\n"));
                legacy = new Settings(root);
                Check(legacy.Max == 10000 && legacy.MaxMax == 10000, "Legacy thresholds above ten m/s2 cap at the new integer maximum");

                File.WriteAllText(path, fixture("max = 1250\nmaxmax = 2500\nthreshold_unit = mm/s2\n"));
                var settings = new Settings(root);
                Check(settings.Max == 1250 && settings.MaxMax == 2500, "New millimetre thresholds load without scaling");
                settings.SaveThresholds(0, 10000);
                var loaded = new Settings(root);
                Check(loaded.Max == 0 && loaded.MaxMax == 10000, "Both integer threshold boundaries persist");
                settings.SaveThresholds(1, 9999);
                loaded = new Settings(root);
                Check(loaded.Max == 1 && loaded.MaxMax == 9999 && Regex.IsMatch(File.ReadAllText(path), @"(?m)^max\s*=\s*1\s*$"), "Whole thresholds persist without decimal places");
                Check(loaded.Port == settings.Port && loaded.Baud == settings.Baud && loaded.Fqbn == settings.Fqbn, "Saving thresholds preserves serial and firmware configuration");
                settings.SavePort("COM999");
                Check(new Settings(root).MaxMax == 9999, "Saving COM port preserves millimetre thresholds");
                settings.SaveThresholds(1250, 2500);
                Check(new[] { "max", "maxmax", "threshold_unit" }.All(key => Regex.Matches(File.ReadAllText(path), @"(?m)^" + key + @"\s*=").Count == 1), "Threshold edits replace entries without duplicating the unit marker");
                string beforeInvalidSave = File.ReadAllText(path);
                Throws(() => settings.SaveThresholds(-1, 2500), "settings_invalid");
                Throws(() => settings.SaveThresholds(1250, 10001), "settings_invalid");
                Throws(() => settings.SaveThresholds(1.5m, 2500), "settings_invalid");
                Throws(() => settings.SaveThresholds(1250, 2.5m), "settings_invalid");
                Check(File.ReadAllText(path) == beforeInvalidSave, "Rejected threshold edits leave the saved configuration intact");
                foreach (string value in new[] { "10001", "1.5", "NaN", "-1" }) {
                    File.WriteAllText(path, fixture("max = " + value + "\nmaxmax = 2500\nthreshold_unit = mm/s2\n"));
                    Throws(() => new Settings(root), "settings_invalid");
                }
                File.WriteAllText(path, fixture("max = 1\nmaxmax = 2\nthreshold_unit = unknown\n"));
                Throws(() => new Settings(root), "settings_invalid");
                string invalidOtherSetting = Regex.Replace(fixture("max = 1\nmaxmax = 2\n"), @"(?m)^baud\s*=.*$", "baud = 1");
                File.WriteAllText(path, invalidOtherSetting);
                Throws(() => new Settings(root), "settings_invalid");
                Check(File.ReadAllText(path) == invalidOtherSetting, "Invalid unrelated settings prevent migration from writing any changes");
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
            public void Hello() { Emit(PacketType.Hello, Protocol.Payload(w => { w.Write(Boot); w.Write((ushort)200); w.Write((ushort)32); w.Write((byte)15); w.Write((byte)4); w.Write((ushort)36); w.Write(0xAD340005u); w.Write((ushort)1); w.Write((byte)1); w.Write((byte)1); w.Write(921600u); })); }
            void Samples()
            {
                ulong time = EspNow;
                Emit(PacketType.Samples, Protocol.Payload(w => {
                    w.Write(Boot); w.Write(0u); w.Write((ushort)4); w.Write((ushort)200); w.Write(time); w.Write(anchorUtc + (long)time - (long)anchorEsp);
                    for (int sensor = 0; sensor < 4; sensor++) {
                        if (index == 4) index += 2;
                        w.Write((byte)sensor); w.Write((byte)1); w.Write(++index); w.Write(0);
                        w.Write((short)Math.Round((1.25f + sensor + ValueOffset) / SampleBlock.RawScale)); w.Write((short)Math.Round(-2.5f / SampleBlock.RawScale)); w.Write((short)Math.Round(9.80665f / SampleBlock.RawScale));
                        w.Write(1.25f + sensor + ValueOffset); w.Write(-2.5f); w.Write(9.80665f);
                        w.Write(10.0f + sensor); w.Write(-20.0f); w.Write(30.0f);
                    }
                }));
                Emit(PacketType.TransportStats, Protocol.Payload(w => {
                    w.Write(Boot); w.Write(0u); w.Write(8u); w.Write(8192u); w.Write(1200u); w.Write(44200u); w.Write(1067u);
                    w.Write((byte)1); w.Write((byte)1); w.Write((ushort)1); w.Write(100000UL); w.Write(0u);
                }));
                nextBlock = ClockSync.MonotonicUs + 100000;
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
                Check(session.Snapshot(false).Samples.Length == 0, "Status polling does not copy measurement history");
                Wait(() => session.Snapshot(false).Transport != null);
                Check(session.Snapshot(false).Transport.QueueCapacity == 8192, "ESP transport diagnostics reach session status");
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
            var control = new RecordingControl();
            var idle = new ComRecordingState(true, false);
            var first = new ComRecordingState(true, true, "pid:first.csv");
            using (var session = new Session(new Settings(root), new FakeEsp())) {
                Check(!session.SetRecording(true), "Recording cannot start before connection");
                session.Start(); Wait(() => session.Snapshot().Streaming);
                control.Update(session, idle);
                Check(!session.Snapshot().RecordingRequested, "An idle COM does not trigger a recording");
                control.Toggle(session); Wait(() => session.Snapshot().Recording);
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
                string linked = session.Snapshot().FilePath;
                Check(linked != manual, "COM start opens a separate recording");
                control.Update(session, first);
                Check(session.Snapshot().FilePath == linked, "Repeated COM state is idempotent");
                control.Toggle(session); Wait(() => !session.Snapshot().Recording);
                control.Update(session, first);
                Check(!session.Snapshot().RecordingRequested, "Manual stop overrides the current COM segment");
                control.Update(session, idle); control.Update(session, new ComRecordingState(true, true, "pid:second.csv"));
                Wait(() => session.Snapshot().Recording);
                string second = session.Snapshot().FilePath;
                Check(second != linked, "COM resume creates a new file");
                control.Update(session, new ComRecordingState(true, true, "pid:third.csv"));
                Wait(() => session.Snapshot().Recording && session.Snapshot().FilePath != second);
                control.Update(session, new ComRecordingState()); Wait(() => !session.Snapshot().Recording);
                Check(session.Snapshot().Running, "Losing COM stops linked recording while preserving acquisition");
                control.Toggle(session); Wait(() => session.Snapshot().Recording);
                control.Update(session, new ComRecordingState());
                Check(session.Snapshot().RecordingRequested, "Unavailable COM permits standalone manual recording");
                control.Update(session, first); control.Update(session, idle);
                Wait(() => !session.Snapshot().Recording);
                Check(!session.Snapshot().RecordingRequested, "COM stop closes the parallel recording");
            }
            control.Update(null, first);
            Check(control.WaitingForComStart, "A COM recording waits while no ESP session exists");
            control.Update(null, idle);
            Check(!control.WaitingForComStart, "COM stop cancels a start waiting for an ESP session");
            using (var session = new Session(new Settings(root), new FakeEsp())) {
                control.Update(null, first);
                session.Start(); Wait(() => session.Snapshot().Streaming);
                control.Update(session, first);
                Check(!control.WaitingForComStart && session.Snapshot().RecordingRequested, "COM recording starts as soon as the live stream is available");
                Wait(() => session.Snapshot().Recording);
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
            SetLanguage(file, "angles", "Translated current inclination angles");
            SetLanguage(file, "sensor_chart_title", "Translated chart: {sensor} ({unit})");
            foreach (string key in new[] { "position_front", "position_center", "position_rear", "position_front_left", "position_front_right", "position_rear_right", "position_rear_left" })
                SetLanguage(file, key, "Translated motion position with a long chart title " + key);
            SetLanguage(file, "title", "Localized acceleration measurement");
            SetLanguage(file, "menu_tools", "Translated configuration tools");
            SetLanguage(file, "menu_firmware", "Translated firmware maintenance");
            SetLanguage(file, "use_filtered", "Translated raw acceleration data");
            SetLanguage(file, "transport_statistics", "Translated transport {link}; cycle {interval}; queue {used}/{capacity}, peak {peak}, {memory}; TX {tx:F1} kB/s {tx_samples}; RX {rx:F1} kB/s {rx_samples:F0}; send {send_ms:F2} ms; incomplete {errors}; display {skipped}");
            SetLanguage(file, "link_usb", "Translated native USB connection");
            SetLanguage(file, "memory_psram", "Translated external queue memory");
            SetLanguage(file, "uart_bandwidth", "Translated output rate exceeds UART capacity; increase the interval or use native USB");
            SetLanguage(file, "max", "Translated warning limit [millimetres per second squared]");
            SetLanguage(file, "maxmax", "Translated upper warning limit [millimetres per second squared]");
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
            SetLanguage(file, "recording_waiting", "Translated COM recording is waiting for the ESP live sensor stream to become available");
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
                        Wait(() => { Application.DoEvents(); return recordingStatus.Text.Contains(language.T("recording_waiting")); });
                        Check(recording.Text == language.T("recording_start") && !recording.Enabled, "Waiting for a live sensor stream keeps COM recording stopped");
                        form.Size = form.MinimumSize; form.PerformLayout();
                        Check(recordingStatus.Height >= recordingStatus.GetPreferredSize(new Size(recordingStatus.MaximumSize.Width, 0)).Height && recordingStatus.Right < form.ClientSize.Width, "Long translated recording-wait state wraps without clipping at minimum window size");
                        using (var bitmap = new Bitmap(form.Width, form.Height)) {
                            form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                            string directory = Path.Combine(root, "screenshots"); Directory.CreateDirectory(directory);
                            bitmap.Save(Path.Combine(directory, "accelerometer-pending-recording-" + form.Width + ".png"));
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
                        var charts = Descendants(form).OfType<Chart>().ToArray(); Check(charts.Length == 4 && charts.All(c => c.Series.Count == 14), "Four separate three-axis charts with threshold lines");
                        var dynamicSelector = Descendants(form).OfType<CheckBox>().Single(c => c.Name == "useFilteredValues");
                        Check(!dynamicSelector.Checked, "Raw Data is unchecked by default and dynamic acceleration is selected");
                        var sourceSamples = Enumerable.Range(0, 4).Select(sensor => {
                            Sample sample = MakeSample(sensor, (uint)sensor, 1000000, 3);
                            sample.DynamicValues[0] = 0.125f;
                            return sample;
                        }).ToArray();
                        form.ShowSamples(sourceSamples);
                        Check(charts.All(c => c.Series["axis_x"].Points.Single().YValues[0] == 0.125), "Unchecked Raw Data shows dynamic acceleration");
                        dynamicSelector.Checked = true;
                        Check(charts.All(c => c.Series["axis_x"].Points.Single().YValues[0] == 3), "Checked Raw Data shows original raw acceleration");
                        dynamicSelector.Checked = false;
                        Check(charts.All(c => c.Series["axis_x"].Points.Single().YValues[0] == 0.125), "Unchecking Raw Data restores dynamic acceleration immediately");
                        dynamicSelector.Checked = true; // Exercise the raw display and its independent thresholds below.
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
                        Check(max.Value == 1250 && maxmax.Value == 2500, "Threshold fields load whole millimetre configuration");
                        Check(max.DecimalPlaces == 0 && maxmax.DecimalPlaces == 0 && max.Minimum == 0 && maxmax.Minimum == 0 && max.Maximum == 10000 && maxmax.Maximum == 10000, "Threshold inputs allow integers from 0 to 10000 mm/s2");
                        Action checkThresholdLines = () => {
                            string[] names = { "threshold_max_positive", "threshold_max_negative", "threshold_maxmax_positive", "threshold_maxmax_negative" };
                            double[] levels = { (double)max.Value / 1000.0, -(double)max.Value / 1000.0, (double)maxmax.Value / 1000.0, -(double)maxmax.Value / 1000.0 };
                            foreach (Chart chart in charts) for (int i = 0; i < names.Length; i++) {
                                Series line = chart.Series[names[i]];
                                Check(line.Color == (i < 2 ? Color.Yellow : Color.Red) && !line.IsVisibleInLegend && line.BorderDashStyle == ChartDashStyle.Dash && line.BorderWidth == 1, "Positive and negative thresholds share the required color and thin dashed style");
                                Check(line.Points.Count == 2 && line.Points[0].XValue == -slider.Value && line.Points[1].XValue == 0 && line.Points.All(p => p.YValues[0] == levels[i]), "Threshold lines span the visible time window at configured signed values");
                            }
                        };
                        checkThresholdLines();
                        max.Value = 1; maxmax.Value = 2;
                        checkThresholdLines();
                        Check(charts.All(c => c.Series["threshold_max_positive"].Points.All(point => point.YValues[0] == 0.001) && c.Series["threshold_maxmax_positive"].Points.All(point => point.YValues[0] == 0.002)), "One mm/s2 plots at 0.001 m/s2 without changing acceleration chart units");
                        max.Value = 1250; maxmax.Value = 2500;
                        var baseline = Enumerable.Range(0, 4).SelectMany(sensor => new[] {
                            MakeSample(sensor, (uint)sensor, 0, 0), MakeSample(sensor, (uint)sensor + 4, 2000000, 0)
                        }).ToArray();
                        form.ShowSamples(baseline.Where(sample => sample.EspUs == 0).ToArray());
                        Check(charts.All(c => c.Series.Take(3).All(s => s.Points.Any(p => !p.IsEmpty))), "Acceleration charts display sensor readings immediately");
                        form.ShowSamples(baseline);
                        Check(charts.SelectMany((chart, sensor) => chart.Series.Take(3).Select((series, axis) =>
                            Math.Abs(series.Points.Last(p => !p.IsEmpty).YValues[0] - baseline.Last(sample => sample.Sensor == sensor).Values[axis]) < 0.000001)).All(matches => matches),
                            "Acceleration charts display current raw sensor readings without calibration");
                        var thresholdSamples = Enumerable.Range(0, 4).Select(i => MakeSample(i, (uint)i, 3000001, 0)).ToArray();
                        foreach (Sample sample in thresholdSamples) sample.Values[2] = 0;
                        thresholdSamples[0].Values[0] = 1.25f;
                        thresholdSamples[1].Values[1] = -1.375f;
                        thresholdSamples[2].Values[2] = 2.625f;
                        thresholdSamples[3].Values[0] = -2.5f;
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
                                    Point edge = chart.PointToScreen(new Point((int)chart.ChartAreas[0].AxisX.ValueToPixelPosition(-slider.Value * 0.37), (int)chart.ChartAreas[0].AxisY.ValueToPixelPosition((double)max.Value / 1000.0)));
                                    bool contrast = Enumerable.Range(-8, 17).SelectMany(dx => Enumerable.Range(-3, 7).Select(dy => bitmap.GetPixel(edge.X - form.Left + dx, edge.Y - form.Top + dy))).Any(color => color.R < 230 && color.G < 230);
                                    Check(contrast, "Yellow threshold retains a visible dark edge against yellow chart alerts");
                                }
                            }
                        }
                        form.ShowSamples(thresholdSamples.Concat(Enumerable.Range(0, 4).Select(i => {
                            Sample sample = MakeSample(i, (uint)i + 4, 4000001, 0); sample.Values[2] = 0; return sample;
                        })).ToArray());
                        Check(charts.All(c => c.BackColor == Color.White), "Newest sample clears alerts while older exceedances remain in chart history");
                        form.ShowSamples(thresholdSamples);
                        maxmax.Value = 3750; max.Value = 1875;
                        checkThresholdLines();
                        Check(charts[1].BackColor == Color.White && charts[2].BackColor == Color.Yellow, "Threshold edits immediately update chart colors");
                        Check(new Settings(root).Max == 1875 && new Settings(root).MaxMax == 3750, "UI threshold edits are persisted immediately");
                        using (var reloaded = new MainForm(new Settings(root), language, port => new FakeEsp(), () => new ComRecordingState(), () => null)) {
                            reloaded.MainMenuStrip.Items.Cast<ToolStripMenuItem>().Single(c => c.Name == "fileMenu").DropDownItems.Cast<ToolStripMenuItem>().Single(c => c.Name == "settingsMenu").PerformClick();
                            var reloadedDialog = reloaded.OwnedForms.Single(c => c.Name == "accelerometerSettings");
                            Check(Descendants(reloadedDialog).OfType<NumericUpDown>().Single(c => c.Name == "max").Value == 1875 && Descendants(reloadedDialog).OfType<NumericUpDown>().Single(c => c.Name == "maxmax").Value == 3750, "Newly opened threshold controls load persisted edits");
                        }
                        max.Value = 10000; maxmax.Value = 10000;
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
                        var filteredValues = Descendants(form).OfType<CheckBox>().Single(c => c.Name == "useFilteredValues");
                        Check(!Descendants(form).Any(c => c.Name == "zeroing"), "Main application has no zeroing control");
                        Check(filteredValues.Text == language.T("use_filtered"), "Filtered-values checkbox reads edited Language.ini value");
                        slider.Value = 1; form.ShowSamples(samples);
                        checkThresholdLines();
                        for (int sensor = 0; sensor < 4; sensor++) for (int axis = 0; axis < 3; axis++) {
                            PlotPoint[] raw = ChartData.Reduce(samples, sensor, axis, samples.Max(s => s.EspUs), slider.Value, Math.Max(100, charts[sensor].Width));
                            Check(charts[sensor].Series[axis].Points.Select(p => p.YValues[0]).SequenceEqual(raw.Select(p => p.Y)), "Chart displays measured acceleration without applying an offset");
                        }
                        angleMode.PerformClick();
                        Check(!filteredValues.Enabled && charts.All(c => c.BackColor == Color.White && c.Series.Skip(3).All(s => s.Points.Count == 0)), "Angle view disables acceleration filtering and hides acceleration thresholds");
                        Check(charts.All(c => c.ChartAreas[0].AxisY.Title == language.T("angle_unit_symbol")) && charts[0].Titles["sensorTitle"].Text == language.F("sensor_chart_title", "sensor", language.AxisName(new Settings(root).ChartAxes[0]), "unit", language.T("angle_unit")), "Angle charts show localized units on the Y axis and in the title");
                        for (int port = 0; port < portChartAxes.Length; port++)
                            Check(charts[port].Titles["sensorTitle"].Text == language.F("sensor_chart_title", "sensor", language.AxisName(portChartAxes[port]), "unit", language.T("angle_unit")), "Dynamic angle title follows its assigned COM axis: " + (port + 1));
                        for (int sensor = 0; sensor < 4; sensor++) for (int axis = 0; axis < 3; axis++) {
                            PlotPoint[] rawAngles = ChartData.Reduce(samples, sensor, axis, samples.Max(s => s.EspUs), slider.Value, Math.Max(100, charts[sensor].Width), true, true);
                            Check(rawAngles.Length > 0 && charts[sensor].Series[axis].Points.Select(p => p.YValues[0]).SequenceEqual(rawAngles.Select(p => p.Y)), "Angle chart displays measured inclination angles without filtering");
                        }
                        Size angleRenderSize = form.Size;
                        foreach (Size size in new[] { new Size(1920, 1080), new Size(1360, 960), form.MinimumSize }) {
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
                        Sample[] shifted = samples.Select(s => MakeSample(s.Sensor, s.Index, s.EspUs, s.Values[0] + 5)).ToArray();
                        form.ShowSamples(shifted);
                        PlotPoint[] shiftedRaw = ChartData.Reduce(shifted, 0, 0, shifted.Max(s => s.EspUs), slider.Value, Math.Max(100, charts[0].Width));
                        Check(charts[0].Series[0].Points.Select(p => p.YValues[0]).SequenceEqual(shiftedRaw.Select(p => p.Y)), "Chart updates directly to changed sensor readings");
                        foreach (Size size in new[] { new Size(1920, 1080), new Size(1360, 960), form.MinimumSize }) {
                            form.Size = size; Application.DoEvents(); form.ShowSamples(samples);
                            var view = new SessionView { Device = new DeviceInfo { SensorMask = 15, Rate = 200, BlockSize = 32, NativeUsb = true, Baud = 921600, RecordIntervalSamples = 3 }, Samples = samples, Running = true, Streaming = true, Synchronized = true, Received = 1234567, Missing = 42, DeviceDropped = 17, Rejected = 3, Overruns = 2, RoundTripMs = 1.25, RecordingRequested = true, Recording = true, FilePath = recordingView.FilePath,
                                Transport = new TransportStatistics { NativeUsb = true, QueueInPsram = true, QueueUsed = 17, QueuePeak = 321, QueueCapacity = 8192, TxBytesPerSecond = 44200, TxSamplesPerSecond = 1067, MaxSendUs = 25000, RecordIntervalSamples = 3, ShortWrites = 2 }, ReceiveBytesPerSecond = 44100, ReceiveSamplesPerSecond = 1066 };
                            form.ShowSession(view); form.PerformLayout();
                            foreach (Control control in Descendants(form).Where(c => c.Name == "maxCaption" || c.Name == "maxmaxCaption" || c.Name == "max" || c.Name == "maxmax" || c.Name == "useFilteredValues" || c.Name == "chartMode" || c.Name == "accelerationMode" || c.Name == "angleMode")) {
                                Check(control.Width >= control.PreferredSize.Width && control.Right <= control.Parent.ClientSize.Width && control.Bottom <= control.Parent.ClientSize.Height, "Long translated threshold label and field fit toolbar: " + control.Name);
                                Point position = form.PointToClient(control.PointToScreen(Point.Empty));
                                Check(position.X + control.Width <= form.ClientSize.Width && position.Y + control.Height <= form.ClientSize.Height, "Threshold label and field stay inside main window: " + control.Name);
                            }
                            Point recordingPosition = form.PointToClient(recording.PointToScreen(Point.Empty));
                            Check(recording.Width >= recording.PreferredSize.Width && recording.Right <= recording.Parent.ClientSize.Width && recording.Bottom <= recording.Parent.ClientSize.Height && recordingPosition.X + recording.Width <= form.ClientSize.Width && recordingPosition.Y + recording.Height <= form.ClientSize.Height, "Long translated recording button fits the wrapping toolbar");
                            var statistics = Descendants(form).OfType<Label>().Single(c => c.Name == "statistics");
                            var status = Descendants(form).OfType<Label>().Single(c => c.Name == "connectionStatus");
                            Check(statistics.Text.Contains(language.T("sensor_vl")) && statistics.Text.Contains("1234567") && statistics.Text.Contains(1.25.ToString("F2")), "Live statistics use localized sensor names and preserve numeric data");
                            Check(statistics.Text.Contains(language.T("link_usb")) && statistics.Text.Contains(language.T("memory_psram")) && statistics.Text.Contains("17/8192") && statistics.Text.Contains(44.2.ToString("F1")), "Transport queue, link, memory and rates read edited Language.ini values");
                            view.Device.NativeUsb = false; view.Device.Rate = 800; view.Device.RecordIntervalSamples = 1;
                            form.ShowSession(view);
                            Check(statistics.Text.Contains(language.T("uart_bandwidth")), "Insufficient UART capacity produces a localized diagnostic");
                            view.Device.NativeUsb = true; view.Device.Rate = 200; view.Device.RecordIntervalSamples = 3;
                            form.ShowSession(view);
                            Check(!statistics.Text.Contains(language.T("uart_bandwidth")), "Native USB does not inherit the UART baud-rate limit");
                            for (int port = 1; port < portChartAxes.Length; port++)
                                Check(statistics.Text.IndexOf(language.T(portSensorKeys[port - 1]), StringComparison.Ordinal) < statistics.Text.IndexOf(language.T(portSensorKeys[port]), StringComparison.Ordinal), "Live sensor summary follows localized C# port order: " + (port + 1));
                            Check(status.Text == language.T("receiving") && Descendants(dialog).OfType<Button>().Single(c => c.Name == "connect").Text == language.T("disconnect"), "Live connection state uses edited language keys");
                            var statusArea = Descendants(form).OfType<Panel>().Single(c => c.Name == "measurementStatusArea");
                            var chartGrid = Descendants(form).Single(c => c.Name == "sensorCharts");
                            Check(statusArea.Height <= form.Font.Height * 6 + 18, "Normal diagnostics reserve at most six text lines instead of an oversized blank area");
                            Rectangle gridBounds = chartGrid.Bounds;
                            Rectangle[] chartBounds = charts.Select(c => c.Bounds).ToArray();
                            int geometryChanges = 0, textChanges = 0;
                            EventHandler geometryChanged = (s, e) => geometryChanges++;
                            EventHandler textChanged = (s, e) => textChanges++;
                            chartGrid.SizeChanged += geometryChanged; chartGrid.LocationChanged += geometryChanged;
                            foreach (Chart chart in charts) { chart.SizeChanged += geometryChanged; chart.LocationChanged += geometryChanged; }
                            statistics.TextChanged += textChanged;
                            var normalTransport = view.Transport;
                            string normalPath = view.FilePath;
                            for (int tick = 0; tick < 12; tick++) {
                                view.Received = tick % 2 == 0 ? 1 : long.MaxValue;
                                view.Transport = tick % 3 == 0 ? null : normalTransport;
                                view.Device.NativeUsb = tick % 3 != 2; view.Device.Rate = 800; view.Device.RecordIntervalSamples = 1;
                                view.Error = tick % 4 == 0 ? new AcquisitionException("log_write_failed", new IOException(new string('x', 800))) : null;
                                view.FilePath = tick % 2 == 0 ? null : normalPath + new string('y', 500);
                                int before = textChanges;
                                form.ShowSession(view); form.PerformLayout();
                                Check(textChanges - before == 1, "A statistics refresh publishes one complete text without hiding transport details between assignments");
                                Check(chartGrid.Bounds == gridBounds && charts.Select((c, i) => c.Bounds == chartBounds[i]).All(v => v), "Pending diagnostics, UART warnings, digit growth and long errors preserve chart geometry");
                            }
                            view.Received = 1234567; view.Transport = normalTransport; view.Device.NativeUsb = true;
                            view.Device.Rate = 200; view.Device.RecordIntervalSamples = 3; view.Error = null; view.FilePath = normalPath;
                            form.ShowSession(view); form.PerformLayout();
                            int stableText = textChanges;
                            for (int tick = 0; tick < 5; tick++) form.ShowSession(view);
                            Check(textChanges == stableText, "Repeated unchanged diagnostics do not replace the label text");
                            Check(geometryChanges == 0, "Live status refreshes cause no transient chart resize or reposition events");
                            Check(statusArea.AutoScroll && statusArea.Height > 0, "Overflowing localized status text remains available in a fixed scrollable viewport");
                            statistics.TextChanged -= textChanged;
                            chartGrid.SizeChanged -= geometryChanged; chartGrid.LocationChanged -= geometryChanged;
                            foreach (Chart chart in charts) { chart.SizeChanged -= geometryChanged; chart.LocationChanged -= geometryChanged; }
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
                        foreach (Size size in new[] { new Size(1920, 1080), new Size(1360, 960), form.MinimumSize }) {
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
                        Check(Math.Abs(Descendants(form).OfType<Chart>().Single(c => c.Name == "sensor0").Series[0].Points.Where(p => !p.IsEmpty).Last().YValues[0] - 1.25) < 0.000001, "Manual recording leaves measured acceleration unchanged");
                        Check(recording.Text == new Language(root).T("recording_stop"), "Recording button offers stop while recording");
                        recording.PerformClick(); Wait(() => { Application.DoEvents(); return !((Session)sessionField.GetValue(form)).Snapshot().Recording; });
                        Check(attempts.SequenceEqual(new[] { "COM998" }), "Startup automatically connects to saved port through simulated transport");
                        var timer = (System.Windows.Forms.Timer)typeof(MainForm).GetField("reconnectTimer", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(form);
                        Check(timer.Enabled && timer.Interval == 10000, "Automatic retry timer runs every ten seconds");
                        Action tick = () => typeof(System.Windows.Forms.Timer).GetMethod("OnTick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(timer, new object[] { EventArgs.Empty });
                        tick(); Check(attempts.Count == 1, "Retry leaves a running connection intact");
                        var chart = Descendants(form).OfType<Chart>().Single(c => c.Name == "sensor0");
                        Check(Math.Abs(chart.Series[0].Points.Last(p => !p.IsEmpty).YValues[0] - 1.25) < 0.000001, "Live fake sensor readings remain unmodified");
                        esp.Boot++; esp.Hello();
                        Wait(() => !((Session)sessionField.GetValue(form)).Snapshot().Running);
                        tick(); Wait(() => { Application.DoEvents(); return esp.Starts == 1; });
                        Check(attempts.SequenceEqual(new[] { "COM998", "COM998" }), "Retry reconnects saved port after simulated device restart");
                        Wait(() => { Application.DoEvents(); return chart.Series[0].Points.Any(p => !p.IsEmpty); });
                        Check(chart.Series[0].Points.Where(p => !p.IsEmpty).All(p => Math.Abs(p.YValues[0] - 1.25) < 0.000001), "Reconnect displays the new live sensor readings unchanged");
                        Interlocked.Exchange(ref comState, new ComRecordingState(true, true, "ui:first.csv"));
                        Wait(() => { Application.DoEvents(); return ((Session)sessionField.GetValue(form)).Snapshot().Recording; });
                        Check(Descendants(form).OfType<Chart>().All(c => c.Series.Take(3).All(s => s.Points.Any(p => !p.IsEmpty))), "COM recording does not alter live acceleration charts");
                        string firstAutoFile = ((Session)sessionField.GetValue(form)).Snapshot().FilePath;
                        esp.ValueOffset = 5;
                        Wait(() => { Application.DoEvents(); return Math.Abs(chart.Series[0].Points.Last(p => !p.IsEmpty).YValues[0] - 6.25) < 0.000001; });
                        Interlocked.Exchange(ref comState, new ComRecordingState(true, true, "ui:second.csv"));
                        Wait(() => { Application.DoEvents(); SessionView active = ((Session)sessionField.GetValue(form)).Snapshot(); return active.Recording && active.FilePath != firstAutoFile; });
                        Check(Math.Abs(chart.Series[0].Points.Last(p => !p.IsEmpty).YValues[0] - 6.25) < 0.000001, "Starting another COM recording leaves live acceleration unchanged");
                        SessionView secondAuto = ((Session)sessionField.GetValue(form)).Snapshot();
                        Wait(() => { Application.DoEvents(); return ((Session)sessionField.GetValue(form)).Snapshot().Received > secondAuto.Received + 8; });
                        Interlocked.Exchange(ref comState, new ComRecordingState(true, false));
                        Wait(() => { Application.DoEvents(); return !((Session)sessionField.GetValue(form)).Snapshot().Recording; });
                        string[][] recordedRows = File.ReadAllLines(secondAuto.FilePath).Skip(1).Select(line => line.Split(';')).ToArray();
                        float minimumRaw = (short)Math.Round(6.25f / SampleBlock.RawScale) * SampleBlock.RawScale;
                        Check(recordedRows.Length > 0 && recordedRows.All(row => row.Length == 20 && double.Parse(row[6], System.Globalization.CultureInfo.InvariantCulture) >= minimumRaw - 0.000001), "COM recordings store the original ADC counts converted to raw acceleration");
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
                string templates = Path.Combine(root, "INI", "Templates"); Directory.CreateDirectory(templates);
                string template = Path.Combine(templates, "Accelerometer.template.ini");
                File.Copy(Path.Combine(args[0], "INI", "Templates", "Accelerometer.template.ini"), template);
                var firstSettings = new Settings(root);
                string settingsPath = Path.Combine(root, "INI", "Accelerometer.ini");
                Check(File.ReadAllBytes(template).SequenceEqual(File.ReadAllBytes(settingsPath)), "Accelerometer first start copies its template");
                Check(firstSettings.Port == "", "Accelerometer defaults do not contain a machine-specific COM port");
                firstSettings.SavePort("COM998");
                File.Delete(template);
                Check(new Settings(root).Port == "COM998", "Accelerometer preserves saved settings without its template");
                File.WriteAllText(settingsPath, Regex.Replace(File.ReadAllText(settingsPath).Replace("sync_interval_s = 30", "sync_interval_s = 5"), @"(?m)^port[ \t]*=[^\r\n]*", "port ="));
                new Settings(root).SaveThresholds(1250, 2500);
                Framing(); TransportAndHistory(); Synchronization(); Logging(root); MultiSensorLogging(root); Reduction(); ThresholdSettings(root); EndToEnd(root); RecordingSynchronization(root); ComRecordingIpc(); ToolWorkflow(root); LanguageGuard(args[0], root); AutomaticConnection(root); Positions(root); PositionUi(root); Ui(root);
                Console.WriteLine("PASS: " + checks + " accelerometer checks; isolated data: " + root); return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
    }
}
