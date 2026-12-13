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
    public static class Tests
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
            byte[] golden = Hex("4143433401092e002a00000078563412020000000100c800020307000000404b4c00000000000000389b786206000000a03f000020c00ae81c418b9b9017");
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
                Check(golden.SequenceEqual(Protocol.Encode(packets[0].Type, packets[0].Sequence, packets[0].Payload)), "Host wire encoding agrees with independent fixture");
            }
            byte[] damaged = (byte[])golden.Clone(); damaged[30] ^= 0x80;
            var recovery = new PacketDecoder(); var recovered = new List<Packet>();
            byte[] stream = Encoding.ASCII.GetBytes("ESP-ROM boot text\r\n").Concat(damaged).Concat(golden).Concat(golden).ToArray();
            foreach (byte value in stream) recovery.Feed(new[] { value }, 1, recovered.Add);
            Check(recovered.Count == 2 && recovery.Rejected >= 1, "Recover after boot text and corrupt CRC");
            var malformed = new Packet { Payload = new byte[12], Type = PacketType.Samples };
            Throws(() => SampleBlock.Read(malformed), "samples_invalid");
            byte[] invalidSensor = golden.Skip(12).Take(46).ToArray(); invalidSensor[12] = 4;
            Throws(() => SampleBlock.Read(new Packet { Payload = invalidSensor }), "samples_invalid");
            byte[] invalidValue = golden.Skip(12).Take(46).ToArray(); Array.Copy(BitConverter.GetBytes(float.NaN), 0, invalidValue, 34, 4);
            Throws(() => SampleBlock.Read(new Packet { Payload = invalidValue }), "samples_invalid");
            foreach (long utc in new[] { -1L, 0L, 253402300800000000L }) {
                byte[] invalidTime = golden.Skip(12).Take(46).ToArray(); Array.Copy(BitConverter.GetBytes(utc), 0, invalidTime, 26, 8);
                Throws(() => SampleBlock.Read(new Packet { Payload = invalidTime }), "samples_invalid");
            }
            byte[] unsynchronized = golden.Skip(12).Take(46).ToArray(); unsynchronized[13] = 0;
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
            sample.Values[0] = value; sample.Values[1] = -value; sample.Values[2] = 9.80665f; return sample;
        }
        static void Logging(string root)
        {
            var block = new SampleBlock { BootId = 99, Dropped = 3, PacketSequence = 4, Rate = 200, Samples = new[] { MakeSample(0, 1, 2000000, 1.234567f), MakeSample(3, 2, 2005000, -5) } };
            block.Samples[0].Flags |= 4;
            block.Samples[1].Flags = 2; block.Samples[1].UtcUs = 0;
            string path, other;
            using (var first = new CsvLog(root))
            using (var second = new CsvLog(root)) { path = first.FilePath; other = second.FilePath; first.Add(block); }
            Check(path != other, "Unique log paths for simultaneous sessions");
            Check(System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(path), @"^\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}(?:_\d+)?\.csv$"), "SimHub filename convention");
            string[] lines = File.ReadAllLines(path); Check(lines.Length == 3, "All queued rows flushed on close");
            string[] row = lines[1].Split(';'); Check(row.Length == 14 && row[5] == "VL" && row[6] == "1.234567" && row[9] == "1" && row[11] == "1" && row[12] == "3", "CSV channel, invariant numeric value, estimated timestamp and loss metadata");
            row = lines[2].Split(';'); Check(row[0] == "" && row[1] == "" && row[5] == "HR" && row[9] == "0" && row[10] == "1", "Unsynchronized timestamps remain empty; FIFO loss retained");
        }
        static void Reduction()
        {
            var samples = Enumerable.Range(0, 12000).Select(i => MakeSample(0, (uint)i, (ulong)i * 5000 + 1, i == 7123 ? 100 : 0)).ToArray();
            PlotPoint[] points = ChartData.Reduce(samples, 0, 0, 60000000, 60, 400);
            Check(points.Length <= 400 && points.Any(p => p.Y == 100), "Decimation bounds chart work while preserving peak");
            Check(points.All(p => p.X >= -60 && p.X <= 0), "60 second chart range");
            Check(ChartData.Reduce(samples, 1, 0, 60000000, 60, 400).Length == 0, "Sensor chart isolation");
            samples[7123].Flags |= 2;
            Check(ChartData.Reduce(samples, 0, 0, 60000000, 60, 400).Any(p => p.Gap), "FIFO overrun introduces visible chart gap");
        }
        sealed class FakeEsp : ITransport
        {
            readonly BlockingCollection<byte[]> incoming = new BlockingCollection<byte[]>();
            readonly PacketDecoder commands = new PacketDecoder();
            byte[] current; int offset;
            uint sequence, index; long nextBlock, anchorUtc; ulong anchorEsp;
            public uint Boot = 0x12345678;
            public int SyncRequests, Starts, Stops;
            public bool IsOpen { get; private set; }
            bool streaming;
            public void Open() { IsOpen = true; }
            public void Close() { IsOpen = false; }
            public void Dispose() { Close(); }
            ulong EspNow { get { return (ulong)ClockSync.MonotonicUs; } }
            void Emit(PacketType type, byte[] payload) { incoming.Add(Protocol.Encode(type, sequence++, payload)); }
            public void Hello() { Emit(PacketType.Hello, Protocol.Payload(w => { w.Write(Boot); w.Write((ushort)200); w.Write((ushort)32); w.Write((byte)15); w.Write((byte)1); w.Write((ushort)12); w.Write(0xAD340001u); })); }
            void Samples()
            {
                ulong time = EspNow;
                Emit(PacketType.Samples, Protocol.Payload(w => {
                    w.Write(Boot); w.Write(0u); w.Write((ushort)4); w.Write((ushort)200);
                    for (int sensor = 0; sensor < 4; sensor++) {
                        if (index == 4) index += 2;
                        w.Write((byte)sensor); w.Write((byte)1); w.Write(++index); w.Write(time); w.Write(anchorUtc + (long)time - (long)anchorEsp);
                        w.Write(1.25f + sensor); w.Write(-2.5f); w.Write(9.80665f);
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
            SetLanguage(file, "acceleration_axis", "Measured acceleration in metres per second squared");
            SetLanguage(file, "title", "Localized acceleration measurement");
            SetLanguage(file, "menu_tools", "Translated configuration tools");
            SetLanguage(file, "menu_firmware", "Translated firmware maintenance");
            SetLanguage(file, "port", "Translated ESP32 serial communication port");
            SetLanguage(file, "refresh_ports", "Translated refresh available serial ports");
            SetLanguage(file, "connect", "Translated open serial connection");
            SetLanguage(file, "firmware_upload", "Translated compile and transfer ESP32 firmware");
            SetLanguage(file, "cli", "Translated Arduino command line executable");
            SetLanguage(file, "board", "Translated complete ESP32 board profile");
            SetLanguage(file, "disconnect", "Translated disconnect");
            SetLanguage(file, "receiving", "Translated receiving and recording all four acceleration sensors");
            SetLanguage(file, "log_write_failed", "Translated recording failure with external diagnostic: {error}");
            SetLanguage(file, "firmware_uploading", "Translated firmware transfer in progress");
            SetLanguage(file, "firmware_complete", "Translated firmware transfer complete");
            SetLanguage(file, "firmware_failed", "Translated firmware tool failure");
            SetLanguage(file, "statistics", "Measured sensors: {sensors} | Acquisition frequency: {rate} Hz/sensor | Received samples: {samples} | Missing samples: {missing} | ESP queue losses: {dropped} | Rejected protocol frames: {rejected} | Sensor FIFO loss flags: {overruns} | Clock synchronization: {sync} (Round-trip time {rtt:F2} ms)");
            var language = new Language(root);
            using (var form = new MainForm(new Settings(root), language))
            {
                Exception failure = null;
                form.StartPosition = FormStartPosition.Manual; form.Location = new Point(-30000, -30000); form.Opacity = 0;
                form.Shown += (sender, shown) => form.BeginInvoke(new Action(() => {
                    // Keep a real outer message loop alive while nested checks pump messages.
                    try {
                        Check(SynchronizationContext.Current is WindowsFormsSynchronizationContext && Application.MessageLoop, "UI checks run under the real STA WinForms message loop");
                        Check(form.Text == language.T("title"), "Translated application title");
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
                        var charts = Descendants(form).OfType<Chart>().ToArray(); Check(charts.Length == 4 && charts.All(c => c.Series.Count == 3), "Four separate three-axis charts");
                        Check(charts.All(c => c.ChartAreas[0].AxisY.LabelAutoFitMinFontSize >= 8 && c.ChartAreas[0].AxisY.IntervalAutoMode == IntervalAutoMode.VariableCount), "Minimum-size charts adapt tick density while retaining readable labels");
                        Check(charts[0].Titles[0].Text.StartsWith("Translated front") && charts[0].Series[0].LegendText == "Translated horizontal X axis", "Translated chart title and legend");
                        var slider = Descendants(form).OfType<TrackBar>().Single(c => c.Name == "timeWindow");
                        Check(slider.Minimum == 1 && slider.Maximum == 60 && slider.Value == 10, "Time slider contract and default");
                        Sample[] samples = Enumerable.Range(0, 1000).Select(i => MakeSample(i % 4, (uint)i, (ulong)i * 5000 + 1, (float)Math.Sin(i / 10.0))).ToArray();
                        foreach (int seconds in new[] { 1, 10, 60 }) {
                            slider.Value = seconds; form.ShowSamples(samples);
                            Check(charts.All(c => c.ChartAreas[0].AxisX.Minimum == -seconds && c.ChartAreas[0].AxisX.Maximum == 0), "Slider changes all charts");
                        }
                        foreach (Size size in new[] { new Size(1360, 960), form.MinimumSize }) {
                            form.Size = size; Application.DoEvents(); form.ShowSamples(samples);
                            var view = new SessionView { Device = new DeviceInfo { SensorMask = 15, Rate = 200 }, Samples = samples, Running = true, Streaming = true, Synchronized = true, Received = 1234567, Missing = 42, DeviceDropped = 17, Rejected = 3, Overruns = 2, RoundTripMs = 1.25 };
                            form.ShowSession(view); form.PerformLayout();
                            var statistics = Descendants(form).OfType<Label>().Single(c => c.Name == "statistics");
                            var status = Descendants(form).OfType<Label>().Single(c => c.Name == "connectionStatus");
                            Check(statistics.Text.Contains(language.T("sensor_vl")) && statistics.Text.Contains("1234567") && statistics.Text.Contains(1.25.ToString("F2")), "Live statistics use localized sensor names and preserve numeric data");
                            Check(status.Text == language.T("receiving") && Descendants(dialog).OfType<Button>().Single(c => c.Name == "connect").Text == language.T("disconnect"), "Live connection state uses edited language keys");
                            foreach (var label in new[] { status, statistics }) {
                                Check(label.Right < form.ClientSize.Width && label.Width <= label.MaximumSize.Width, "Live text wraps to the current viewport: " + label.Name + " " + label.Bounds + " limit=" + label.MaximumSize + " client=" + form.ClientSize);
                                Check(label.Height >= label.GetPreferredSize(new Size(label.MaximumSize.Width, 0)).Height, "Multiline status and statistics are not vertically clipped");
                            }
                            Check(charts.All(c => c.Titles["accelerationAxisCaption"].Text == language.T("acceleration_axis") && TextRenderer.MeasureText(c.Titles["accelerationAxisCaption"].Text, c.Titles["accelerationAxisCaption"].Font).Width < c.Width), "Long acceleration unit captions fit horizontally above minimum-size plots");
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
            using (var form = new MainForm(new Settings(root), new Language(root), port => { attempts.Add(port); esp = new FakeEsp(); return esp; })) {
                Exception failure = null;
                form.StartPosition = FormStartPosition.Manual; form.Location = new Point(-30000, -30000); form.Opacity = 0;
                form.Shown += (sender, shown) => form.BeginInvoke(new Action(() => {
                    try {
                        Wait(() => { Application.DoEvents(); return esp.Starts == 1; });
                        Check(attempts.SequenceEqual(new[] { "COM998" }), "Startup automatically connects to saved port through simulated transport");
                        var timer = (System.Windows.Forms.Timer)typeof(MainForm).GetField("reconnectTimer", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(form);
                        Check(timer.Enabled && timer.Interval == 10000, "Automatic retry timer runs every ten seconds");
                        Action tick = () => typeof(System.Windows.Forms.Timer).GetMethod("OnTick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(timer, new object[] { EventArgs.Empty });
                        tick(); Check(attempts.Count == 1, "Retry leaves a running connection intact");
                        esp.Boot++; esp.Hello();
                        var sessionField = typeof(MainForm).GetField("session", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                        Wait(() => !((Session)sessionField.GetValue(form)).Snapshot().Running);
                        tick(); Wait(() => { Application.DoEvents(); return esp.Starts == 1; });
                        Check(attempts.SequenceEqual(new[] { "COM998", "COM998" }), "Retry reconnects saved port after simulated device restart");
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
                File.WriteAllText(Path.Combine(root, "INI", "Accelerometer.ini"), File.ReadAllText(Path.Combine(args[0], "INI", "Accelerometer.ini")).Replace("sync_interval_s = 30", "sync_interval_s = 5"));
                Framing(); Synchronization(); Logging(root); Reduction(); EndToEnd(root); ToolWorkflow(root); LanguageGuard(args[0], root); AutomaticConnection(root); Ui(root);
                Console.WriteLine("PASS: " + checks + " accelerometer checks; isolated data: " + root); return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
    }
}
