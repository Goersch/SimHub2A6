using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using System.Windows.Forms.DataVisualization.Charting;
using SimHub2SimRig.Com;
using SimHub2SimRig.HMI;
using SimHub2SimRig.Shared;

namespace SimHub2SimRig.Tests
{
    public static partial class TestProgram
    {
        static void SetStepField(Engine engine, string name, bool value)
        { typeof(Engine).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(engine, value); }

        static void StepResponseBackend()
        {
            string isolated = Prepare(root);
            string general = Path.Combine(isolated, "INI", Configuration.FileName);
            File.WriteAllText(general, File.ReadAllText(general).Replace("actual_position_poll_interval_ms = 50", "actual_position_poll_interval_ms = 1000"));
            var c = new Configuration(isolated);
            c.Axes[4].Pitch *= 2;
            var frames = new ConcurrentQueue<byte[]>();
            var triggerTimes = new ConcurrentQueue<DateTime>();
            int failReads = 0;
            Func<BusConfig, IWire> factory = bus => {
                var wire = new VirtualWire(bus.Axes);
                foreach (int a in bus.Axes) wire.Set(a, 0x4005, 0);
                wire.Override = frame => {
                    frames.Enqueue((byte[])frame.Clone());
                    if (frame[0] == 0 && frame[1] == 6 && (frame[2] << 8 | frame[3]) == 0x0415 && frame[5] == 1)
                    {
                        triggerTimes.Enqueue(wire.LastTransmissionAt);
                        // The recorder must retain the rising-edge timestamp,
                        // not the later return from a slow transport/trigger reset.
                        Thread.Sleep(20);
                    }
                    if (Volatile.Read(ref failReads) != 0 && frame[1] == 3 && (frame[2] << 8 | frame[3]) == 0x4016)
                        throw new IOException("step response test read failure");
                    return null;
                };
                return wire;
            };
            var engine = new Engine(c, true, factory);
            try
            {
                Throws<InvalidOperationException>(() => engine.Handle(new Request { Operation = "stepresponse.open" }), "Step response requires initialized Com");
                engine.Bus.Connect(factory); SetStepField(engine, "initialized", true);
                engine.Handle(new Request { Operation = "sender.mode", SenderMode = "simhub_cycle" });
                engine.Start();
                SetStepField(engine, "connected", true);
                Throws<InvalidOperationException>(() => engine.Handle(new Request { Operation = "stepresponse.open" }), "Connected SimHub locks step response");
                SetStepField(engine, "connected", false);
                foreach (string field in new[] { "maintenance", "analysis", "a6Setup" })
                {
                    SetStepField(engine, field, true);
                    Throws<InvalidOperationException>(() => engine.Handle(new Request { Operation = "stepresponse.open" }), "Other dialog locks step response: " + field);
                    SetStepField(engine, field, false);
                }
                Throws<InvalidOperationException>(() => engine.Handle(new Request { Operation = "stepresponse.start", Axes = new[] { 1 }, HeightMm = 20, Seconds = 1 }), "Start requires open dialog");
                engine.Handle(new Request { Operation = "stepresponse.open" });
                Until(() => !engine.Snapshot().Busy, "Opening centers axes", 8);
                Check(engine.Snapshot().StepResponse && !engine.Snapshot().Connected, "Exclusive step response mode published over status");
                Check(string.IsNullOrEmpty(engine.Snapshot().LastError), "Opening centers without a device error");
                foreach (string operation in new[] { "maintenance.open", "analysis.open", "leveling.start", "loads.save", "mode", "sender.mode" })
                    Throws<InvalidOperationException>(() => engine.Handle(new Request { Operation = operation, Mode = "center", SenderMode = "oversampling" }), "Step response locks conflicting operation " + operation);
                Check(!engine.HandlePosition(1, 90000, true), "Direct motion dispatch cannot bypass step response interlock");
                int[] before = engine.Snapshot().LatestPositions;
                using (var udp = new UdpClient())
                {
                    byte[] data = System.Text.Encoding.ASCII.GetBytes("START;POSITIONS 90000 90000 90000 90000 90000 90000 90000;SHUTDOWN");
                    udp.Send(data, data.Length, new IPEndPoint(IPAddress.Loopback, c.Ini.Int("simhub", "udp_port")));
                }
                Thread.Sleep(150);
                Check(!engine.Stop.IsSet && !engine.GameRunning && !engine.Snapshot().Connected && before.SequenceEqual(engine.Snapshot().LatestPositions), "All UDP telegrams are discarded without connection, recording or shutdown side effects");
                foreach (double height in new[] { 9.0, 201, double.NaN, double.PositiveInfinity })
                    Throws<ArgumentException>(() => engine.Handle(new Request { Operation = "stepresponse.start", Axes = new[] { 1 }, HeightMm = height, Seconds = 1 }), "Backend validates stroke height");
                foreach (double seconds in new[] { 0.0, 11, double.NaN, double.PositiveInfinity })
                    Throws<ArgumentException>(() => engine.Handle(new Request { Operation = "stepresponse.start", Axes = new[] { 1 }, HeightMm = 20, Seconds = seconds }), "Backend validates pause");
                foreach (int[] axes in new[] { new int[0], new[] { 0 }, new[] { 8 }, new[] { 4 }, new[] { 4, 5, 6 } })
                    Throws<ArgumentException>(() => engine.Handle(new Request { Operation = "stepresponse.start", Axes = axes, HeightMm = 20, Seconds = 1 }), "Partial hub and invalid groups are rejected");
                engine.Offsets[3] = 1;
                Throws<ArgumentException>(() => engine.Handle(new Request { Operation = "stepresponse.start", Axes = new[] { 4, 5, 6, 7 }, HeightMm = 200, Seconds = 1 }), "Calibrated offsets cannot exceed configured travel");
                engine.Offsets[3] = 0;
                c.Axes[4].Speed /= 2; c.Axes[4].Accel += 100;
                byte[] ignored; while (frames.TryDequeue(out ignored)) { }
                DateTime ignoredTime; while (triggerTimes.TryDequeue(out ignoredTime)) { }
                engine.Handle(new Request { Operation = "stepresponse.start", Axes = Enumerable.Range(1, 7).ToArray(), HeightMm = 200, Seconds = 1 });
                Until(() => engine.Snapshot().Recording, "Step response opens SA recording");
                string name = engine.Handle(new Request { Operation = "recording.status" }).Status.RecordingFile;
                Check(name.StartsWith("SA_", StringComparison.Ordinal), "Acquisition observer reports SA file");
                Equal("", engine.Snapshot().StepResponseFile, "Open recording is not announced as a completed response");
                Throws<InvalidOperationException>(() => engine.Handle(new Request { Operation = "stepresponse.start", Axes = new[] { 1 }, HeightMm = 20, Seconds = 1 }), "Concurrent starts rejected");
                Throws<InvalidOperationException>(() => engine.Handle(new Request { Operation = "stepresponse.close" }), "Close cannot release exclusivity during travel");
                Until(() => engine.Snapshot().StepResponseFile == name, "Com announces the completed response by its exact filename", 12);
                using (var closedFile = new FileStream(c.PathFor("LOG/SimHubData/" + name), FileMode.Open, FileAccess.Read, FileShare.None))
                    Check(closedFile.Length > 0, "Completion is published only after closing the CSV writer");
                Until(() => !engine.Snapshot().Busy, "Complete step response returns to center", 12);
                Equal(name, Json.Decode<Status>(Json.Encode(engine.Snapshot())).StepResponseFile, "Completed filename remains available through the status contract after the job ends");
                Equal("", engine.Snapshot().LastError, "Maximum 200-mm stroke completes successfully");
                Check(!engine.Snapshot().Recording && engine.Snapshot().StepResponse, "Recording closes while dialog retains exclusivity");
                Sample[] samples = engine.Recordings.Read(name).ToArray();
                Check(samples.Length > 30, "Position acquisition is not limited by the one-second telemetry polling setting");
                var changes = samples.Select(s => Math.Round(s.Target[0], 3)).Distinct().OrderBy(v => v).ToArray();
                Check(changes.SequenceEqual(new[] { -100.0, 0, 100 }), "CSV contains +/- half-stroke and center");
                double[] sequence = samples.Select(s => Math.Round(s.Target[0], 3)).Where((v, i) => i == 0 || Math.Abs(v - samples[i - 1].Target[0]) > .01).ToArray();
                if (sequence.Length > 0 && sequence[0] == 0) sequence = sequence.Skip(1).ToArray();
                Check(sequence.SequenceEqual(new[] { 100.0, -100, 100, 0 }), "Requested four-stage target sequence is preserved");
                Check(samples.All(s => Enumerable.Range(3, 4).All(i => Math.Abs(s.Target[i] - s.Target[3]) < .001)), "Hub targets remain parallel in every CSV row");
                Check(engine.Recorder.Axes.Skip(3).All(a => a.Speed == c.Axes[4].Speed && a.Accel == c.Axes[4].Accel), "All hub drives share the conservative motion profile despite individual configuration differences");
                Check(samples.Any(s => Math.Abs(s.Actual[6] - 100) < .01) && samples.Any(s => Math.Abs(s.Actual[6] + 100) < .01), "CSV includes actual feedback from all hub axes");
                foreach (int axis in c.Enabled())
                {
                    int count = frames.Count(f => f[0] == axis && f[1] == 3 && (f[2] << 8 | f[3]) == 0x4016);
                    Check(count > 10, "Each enabled axis is acquired continuously: " + axis);
                }
                foreach (int axis in Enumerable.Range(4, 4))
                {
                    byte[][] writes = frames.Where(f => f[0] == axis && f[1] == 16 && (f[2] << 8 | f[3]) == 0x1106).ToArray();
                    Equal(4, writes.Length, "Each hub axis receives exactly four setpoints");
                    byte[] speed = frames.First(f => f[0] == axis && f[1] == 6 && (f[2] << 8 | f[3]) == 0x1108);
                    Near(c.Axes[4].Speed, (speed[4] << 8 | speed[5]) * c.Axes[axis - 1].Pitch / 60.0, "Hub speed in mm/s stays equal with differing spindle pitches");
                }
                Check(!frames.Any(f => f[0] >= 4 && f[1] == 6 && (f[2] << 8 | f[3]) == 0x0415), "Hub movement uses broadcast triggers exclusively");
                string[] csvLines = File.ReadAllLines(c.PathFor("LOG/SimHubData/" + name));
                int columns = csvLines[0].Split(';').Length;
                Check(csvLines.Skip(1).All(line => line.Split(';').Length == columns), "CSV remains rectangular at maximum acquisition speed");
                int targetTimeColumn = Array.IndexOf(csvLines[0].Split(';'), "TargetPositionTimestamp");
                Check(targetTimeColumn >= 0, "SA CSV includes the movement-trigger timestamp for its common target");
                DateTime[] transmitted = triggerTimes.ToArray();
                var targetRows = csvLines.Skip(1).Select(line => line.Split(';')).ToArray();
                int targetColumn = Array.IndexOf(csvLines[0].Split(';'), "TargetPosition1");
                var changesAt = targetRows.Where((row, i) => i > 0 && row[targetColumn] != targetRows[i - 1][targetColumn]).ToArray();
                Equal(4, changesAt.Length, "Exactly four target transitions are recorded");
                DateTime firstRowAt = DateTime.Parse(targetRows[0][0], System.Globalization.CultureInfo.InvariantCulture);
                for (int step = 0; step < 4; step++)
                {
                    DateTime expected = transmitted.Skip(step * c.Buses.Length).Take(c.Buses.Length).Min();
                    DateTime captured = DateTime.Parse(changesAt[step][targetTimeColumn], System.Globalization.CultureInfo.InvariantCulture);
                    Equal(expected.Ticks, captured.Ticks, "Setpoint time is the rising trigger's wire-transmission time");
                    DateTime rowAt = DateTime.Parse(changesAt[step][0], System.Globalization.CultureInfo.InvariantCulture);
                    Check((rowAt - captured).TotalMilliseconds >= 10, "Trigger time is retained even when the next CSV row is much later");
                    Sample changedSample = samples.First(sample => Math.Abs(sample.Seconds - (rowAt - firstRowAt).TotalSeconds) < .000001 &&
                        Math.Abs(sample.Target[0] - double.Parse(changesAt[step][targetColumn], System.Globalization.CultureInfo.InvariantCulture)) < .000001);
                    Near(Math.Max(0, (captured - firstRowAt).TotalSeconds), changedSample.TargetSeconds.Value, "CSV reader exposes the actual target event time");
                }
                Check(Enumerable.Range(1, 7).All(a => csvLines[0].Contains("ActualPositionTimestamp" + a) && csvLines[0].Contains("ActualPositionAgeMs" + a)), "Per-axis feedback timestamps and ages use the standard CSV schema");
                double firstNegative = samples.First(s => s.Target[0] < -99).Seconds;
                double secondPositive = samples.First(s => s.Target[0] > 99 && s.Seconds > firstNegative).Seconds;
                double finalCenter = samples.First(s => Math.Abs(s.Target[0]) < .01 && s.Seconds > secondPositive).Seconds;
                Check(firstNegative >= .95 && secondPositive - firstNegative >= .95 && finalCenter - secondPositive >= .95, "CSV records all three requested pauses");
                engine.Handle(new Request { Operation = "stepresponse.start", Axes = new[] { 1 }, HeightMm = 10, Seconds = 10 });
                Until(() => engine.Snapshot().Recording, "Second response starts without reopening dialog");
                engine.OperationStop.Set();
                Until(() => !engine.Snapshot().Busy, "Cancellation finishes acquisition and centers", 8);
                Check(!engine.Snapshot().Recording && engine.Recordings.Files().Count(f => f.StartsWith("SA_")) == 2, "Cancellation closes a separate partial SA file");
                Interlocked.Exchange(ref failReads, 1);
                engine.Handle(new Request { Operation = "stepresponse.start", Axes = new[] { 1 }, HeightMm = 10, Seconds = 1 });
                Until(() => !engine.Snapshot().Busy, "Feedback failure releases acquisition workers", 8);
                Check(engine.Snapshot().LastError.Contains("Step response acquisition failed") && !engine.Snapshot().Recording, "Device read failure is reported and CSV is closed");
                Interlocked.Exchange(ref failReads, 0);
                engine.Handle(new Request { Operation = "stepresponse.close" });
                Until(() => !engine.Snapshot().Busy, "Closing restores idle motion", 8);
                Check(!engine.Snapshot().StepResponse && !engine.HandlePosition(1, 90000), "Closing keeps old targets disarmed");
            }
            finally { Interlocked.Exchange(ref failReads, 0); engine.RequestShutdown(); SetStepField(engine, "initialized", false); engine.Dispose(); }

            double now = 0;
            using (var recorder = new Recorder(c, () => now))
            {
                recorder.SetRunning(true, "SA_"); now = 31; recorder.Tick(.01);
                Check(recorder.IsRecording, "Long pauses do not invoke SimHub's recording inactivity cutoff");
            }
        }

        static T StepControl<T>(Control parent, string name) where T : Control
        {
            foreach (Control child in parent.Controls)
            {
                if (child.Name == name) return (T)child;
                T nested = StepControl<T>(child, name); if (nested != null) return nested;
            }
            return null;
        }

        static void StepResponseZeroOrigins()
        {
            var c = new Configuration(Prepare(root));
            var engine = new Engine(c, true);
            double[] origins = { 0, 0, 0, 2, 1.25, .25, .75 };
            try
            {
                engine.Bus.Connect(bus => { var wire = new VirtualWire(bus.Axes); foreach (int a in bus.Axes) wire.Set(a, 0x4005, 0); return wire; });
                SetStepField(engine, "initialized", true);
                Array.Copy(origins, engine.Offsets, origins.Length);
                engine.Handle(new Request { Operation = "stepresponse.open" });
                Until(() => !engine.Snapshot().Busy, "Calibrated rig centers before the response", 8);
                engine.Handle(new Request { Operation = "stepresponse.start", Axes = new[] { 4, 5, 6, 7 }, HeightMm = 20, Seconds = 1 });
                Until(() => !engine.Snapshot().Busy, "Calibrated hub response completes", 12);
                Equal("", engine.Snapshot().LastError, "Calibrated positions still satisfy the physical completion check");
                string name = engine.Snapshot().StepResponseFile;
                Sample[] samples = engine.Recordings.Read(name).ToArray();
                Check(samples.Length > 10, "Calibrated response records position feedback");
                Check(samples[0].Target.All(value => value == 0) && samples[0].Actual.All(value => value == 0), "New CSV target and actual traces start at zero on all axes");
                Check(samples.Any(sample => sample.Target[3] == 10) && samples.Any(sample => sample.Target[3] == -10), "Stroke amplitude is independent of calibrated offsets");
                Check(samples.All(sample => sample.Target.Skip(3).All(value => value == sample.Target[3])), "All four hub target columns describe the same relative setpoint");
                string[] lines = File.ReadAllLines(c.PathFor("LOG/SimHubData/" + name));
                string[] header = lines[0].Split(';');
                foreach (int axis in Enumerable.Range(4, 4))
                {
                    int stampColumn = Array.IndexOf(header, "ActualPositionTimestamp" + axis), actualColumn = Array.IndexOf(header, "ActualPosition" + axis);
                    string[] firstReading = lines.Skip(1).Select(line => line.Split(';')).First(row => row[stampColumn].Length > 0);
                    Near(0, double.Parse(firstReading[actualColumn], System.Globalization.CultureInfo.InvariantCulture), "First measured feedback starts at zero for axis " + axis);
                    Check(Math.Abs(engine.Motion.PositionMm(axis) - c.Axes[axis - 1].Zero - origins[axis - 1]) < .001, "Physical calibrated center remains in effect for axis " + axis);
                }
            }
            finally { engine.RequestShutdown(); SetStepField(engine, "initialized", false); engine.Dispose(); }

            // Older SA files contained per-axis calibrated coordinates, including
            // initial rows whose feedback had not yet been acquired on every bus.
            string legacy = "SA_legacy_offsets.csv";
            string[] columns = new[] { "Timestamp" }.Concat(new[] { "TargetPosition", "CalculatedActualPosition", "ActualPosition", "ActualPositionTimestamp" }
                .SelectMany(prefix => Enumerable.Range(1, 7).Select(axis => prefix + axis))).ToArray();
            var rows = new System.Collections.Generic.List<string> { string.Join(";", columns) };
            for (int step = 0; step < 3; step++)
            {
                double target = step == 2 ? 10 : 0, actual = step == 2 ? 9 : 0;
                Func<double, string> format = value => value.ToString("F6", System.Globalization.CultureInfo.InvariantCulture);
                rows.Add(string.Join(";", new[] { "2026-01-01 10:00:0" + step + ".000" }
                    .Concat(origins.Select((origin, i) => format(origin + (i >= 3 ? target : 0))))
                    .Concat(origins.Select((origin, i) => format(origin + (i >= 3 ? target : 0))))
                    .Concat(origins.Select((origin, i) => step == 0 && i >= 3 ? "0" : format(origin + (i >= 3 ? actual : 0))))
                    .Concat(Enumerable.Range(0, 7).Select(i => step == 0 && i >= 3 ? "" : "2026-01-01 10:00:0" + step + ".000"))));
            }
            string legacyPath = c.PathFor("LOG/SimHubData/" + legacy);
            File.WriteAllLines(legacyPath, rows);
            var recordings = new Recordings(c);
            Sample[] preview = recordings.Preview(legacy);
            Check(preview.Take(2).All(sample => sample.Target.All(value => value == 0) && sample.Actual.All(value => value == 0)), "Legacy preview removes origins without showing missing initial feedback as negative displacement");
            Check(preview[2].Target.Skip(3).All(value => value == 10) && preview[2].Actual.Skip(3).All(value => value == 9), "Legacy preview preserves actual tracking error and common stroke amplitude");
            Near(2, recordings.Read(legacy).First().Target[3], "Raw legacy reads retain stored calibrated coordinates");
            File.WriteAllLines(c.PathFor("LOG/SimHubData/normal_offsets.csv"), rows);
            Near(2, recordings.Preview("normal_offsets.csv")[0].Target[3], "Normal analysis preview retains its original coordinate system");
        }

        static void StepResponseLinearPreview()
        {
            var c = new Configuration(Prepare(root));
            string dir = c.PathFor("LOG/SimHubData"); Directory.CreateDirectory(dir);
            string name = "SA_linear_feedback.csv", path = Path.Combine(dir, name);
            DateTime start = new DateTime(2026, 1, 1, 10, 0, 0);
            Func<double, string> stamp = seconds => start.AddSeconds(seconds).ToString("yyyy-MM-dd HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture);
            string[] columns = new[] { "Timestamp" }.Concat(new[] { "TargetPosition", "CalculatedActualPosition", "ActualPosition", "ActualPositionTimestamp" }
                .SelectMany(prefix => Enumerable.Range(1, 7).Select(axis => prefix + axis))).ToArray();
            var lines = new System.Collections.Generic.List<string> { string.Join(";", columns) };
            double[][] values = { new[] { 0.0, 0, 10, 10, 20 }, new[] { 0.0, 10, 10, 30, 30 }, new[] { 0.0, 5, 5, 15, 15 } };
            double[][] measuredAt = { new[] { 0.0, 0, 1, 1, 2 }, new[] { 0.0, .5, .5, 1.5, 1.5 }, new[] { double.NaN, .25, .25, 1.25, 1.25 } };
            for (int row = 0; row < 5; row++)
            {
                var fields = new System.Collections.Generic.List<string> { stamp(row * .5) };
                fields.AddRange(Enumerable.Range(1, 7).Select(axis => axis >= 4 && row > 0 && row < 4 ? "10" : "0"));
                fields.AddRange(Enumerable.Range(1, 7).Select(axis => axis >= 4 && row > 0 && row < 4 ? "10" : "0"));
                fields.AddRange(Enumerable.Range(1, 7).Select(axis => (axis >= 4 && axis <= 6 ? values[axis - 4][row] : 0).ToString("F6", System.Globalization.CultureInfo.InvariantCulture)));
                fields.AddRange(Enumerable.Range(1, 7).Select(axis => axis == 7 || axis >= 4 && double.IsNaN(measuredAt[axis - 4][row]) ? "" : stamp(axis >= 4 ? measuredAt[axis - 4][row] : row * .5)));
                lines.Add(string.Join(";", fields));
            }
            File.WriteAllLines(path, lines);
            string original = File.ReadAllText(path);
            var recordings = new Recordings(c);
            Sample[] preview = recordings.Preview(name);
            Equal(5, preview.Length, "Interpolation preserves the preview's timestamps and sample count");
            Near(5, preview[1].Actual[3], "Held axis 4 value is linearly interpolated between real acquisitions");
            Near(15, preview[3].Actual[3], "The next axis 4 interval also has no artificial held-value stair");
            Near(20, preview[2].Actual[4], "Axis 5 uses its own asynchronous acquisition times");
            Near(2.5, preview[1].Actual[5], "Axis 6 interpolation respects delayed measurement timestamps");
            Near(7.5, preview[2].Actual[5], "Axis 6 slope is measured from its own time origin");
            Near(30, preview[4].Actual[4], "No extrapolation beyond the final actual measurement");
            Check(preview.All(sample => sample.Actual[6] == 0), "Missing actual feedback is not invented");
            Check(preview.Select(sample => sample.Target[3]).SequenceEqual(new[] { 0.0, 10, 10, 10, 0 }), "Commanded step changes are preserved");
            Near(0, recordings.Read(name).ElementAt(1).Actual[3], "Raw CSV reads retain the acquired held values");
            Equal(original, File.ReadAllText(path), "Preview interpolation never rewrites the recorded CSV");
            Sample[] reduced = recordings.Preview(name, 4);
            Check(reduced.Length <= 4, "Interpolated previews retain the existing point limit");
            Near(7.5, reduced.Single(sample => sample.Seconds == 1).Actual[5], "Reduced preview points use the original acquisition stream");
            File.WriteAllLines(Path.Combine(dir, "normal_linear_feedback.csv"), lines);
            Near(0, recordings.Preview("normal_linear_feedback.csv")[1].Actual[3], "Ordinary analysis recordings keep their existing display values");
            File.WriteAllLines(Path.Combine(dir, "SA_without_feedback_times.csv"), lines.Select(line => string.Join(";", line.Split(';').Take(22))));
            Near(0, recordings.Preview("SA_without_feedback_times.csv")[1].Actual[3], "Files without acquisition timestamps use their recorded row points");
        }

        static Exception stepUiFailure;
        static void AssertTargetJumps(Series target)
        {
            bool changed = false;
            for (int i = 1; i < target.Points.Count; i++)
            {
                if (target.Points[i].YValues[0] == target.Points[i - 1].YValues[0]) continue;
                changed = true;
                Near(target.Points[i - 1].XValue, target.Points[i].XValue, "Every setpoint change is vertical, never a diagonal ramp");
            }
            Check(changed, "The target plot includes at least one vertical step");
        }
        static void StepResponseUi()
        {
            stepUiFailure = null;
            var previous = SynchronizationContext.Current;
            bool previousThreadChecks = Control.CheckForIllegalCrossThreadCalls;
            Control.CheckForIllegalCrossThreadCalls = true;
            // These tests pump DoEvents instead of Application.Run. Preserve a
            // UI dispatcher across direct async entry points and test waits.
            var dispatcher = new WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(dispatcher);
            ThreadExceptionEventHandler capture = (sender, args) => stepUiFailure = args.Exception;
            Application.ThreadException += capture;
            try
            {
                StepResponseUiCore();
                if (stepUiFailure != null) throw new InvalidOperationException("Step response UI event failed", stepUiFailure);
            }
            finally
            {
                Application.ThreadException -= capture;
                Control.CheckForIllegalCrossThreadCalls = previousThreadChecks;
                SynchronizationContext.SetSynchronizationContext(previous);
                // WinForms shares the dispatcher's marshalling control across
                // this STA. CleanupTestThread releases it after all tests and
                // pending async continuations have finished.
            }
        }

        static void StepUiUntil(Func<bool> condition, string message, double seconds = 8)
        {
            UiUntil(() => {
                if (stepUiFailure != null) throw new InvalidOperationException("Step response UI event failed", stepUiFailure);
                return condition();
            }, message, seconds);
        }

        static void StepResponseUiCore()
        {
            string isolated = Prepare(root), pipe = "SimHub2SimRig.StepResponseTest." + Guid.NewGuid().ToString("N");
            var c = new Configuration(isolated);
            var engine = new Engine(c, true);
            try
            {
                engine.Bus.Connect(bus => { var wire = new VirtualWire(bus.Axes); foreach (int a in bus.Axes) wire.Set(a, 0x4005, 0); return wire; }); SetStepField(engine, "initialized", true);
                string dir = c.PathFor("LOG/SimHubData"); Directory.CreateDirectory(dir);
                string header = "Timestamp;" + string.Join(";", Enumerable.Range(1, 7).Select(a => "TargetPosition" + a));
                string csv = header + "\n2026-01-01 10:00:00.000;0;0;0;0;0;0;0\n2026-01-01 10:00:01.000;10;10;10;10;10;10;10\n";
                File.WriteAllText(Path.Combine(dir, "SA_response.csv"), csv);
                File.WriteAllText(Path.Combine(dir, "sa_lowercase.csv"), csv);
                File.WriteAllText(Path.Combine(dir, "normal.csv"), csv);
                using (var server = new PipeServer(engine, pipe))
                {
                    server.Start();
                    var ui = new UiContext(isolated, pipe);
                    using (var main = new MainForm(ui))
                    {
                        ((System.Windows.Forms.Timer)typeof(MainForm).GetField("refresh", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(main)).Stop();
                        var menu = main.MainMenuStrip.Items.OfType<ToolStripMenuItem>().Single(i => i.Name == "toolsMenu").DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Name == "stepResponseMenu");
                        var status = engine.Snapshot(); status.Initialized = false; main.UpdateStatus(status);
                        Check(!menu.Enabled, "Step response menu unavailable before INIT");
                        status.Initialized = true; main.UpdateStatus(status); Check(menu.Enabled, "Idle Com enables Tools step response");
                        status.Connected = true; main.UpdateStatus(status); Check(!menu.Enabled, "SimHub connection disables step response menu");
                        status.Connected = false; status.Analysis = true; main.UpdateStatus(status); Check(!menu.Enabled, "Analysis disables step response menu");
                        status.Analysis = false; status.Maintenance = true; main.UpdateStatus(status); Check(!menu.Enabled, "Maintenance disables step response menu");
                        engine.Handle(new Request { Operation = "stepresponse.open" });
                        Until(() => !engine.Snapshot().Busy, "UI backend centering completes", 8);
                        ui.Status = engine.Snapshot(); main.UpdateStatus(ui.Status);
                        using (var form = new AnalysisForm(ui, true))
                        {
                            Action<Status> updateForm = value => {
                                // DoEvents restores its previous context. Use the
                                // dispatcher Application.Run supplies in the HMI
                                // at each direct asynchronous test entry point.
                                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                                form.UpdateStatus(value);
                            };
                            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                            form.Show();
                            var files = (ListBox)typeof(AnalysisForm).GetField("files", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                            StepUiUntil(() => files.Items.Count == 2, "Step response shows only SA-prefixed recordings");
                            StepUiUntil(() => ((Sample[])typeof(AnalysisForm).GetField("samples", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form)).Length == 2, "Selected SA CSV preview loads");
                            var groups = StepControl<GroupBox>(form, "stepAxisGroups"); Check(groups != null, "Axis selectors are inside a GroupBox");
                            var hub = StepControl<RadioButton>(form, "stepGroup3");
                            var front = StepControl<RadioButton>(form, "stepGroup0");
                            hub.Checked = true;
                            var axes = (CheckBox[])typeof(AnalysisForm).GetField("axes", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                            Check(axes.Skip(3).All(a => a.Checked), "Hub selector enables all four chart/motion axes");
                            Check(!front.Checked && !axes.Take(3).Any(axis => axis.Checked), "Radio selection chooses only the complete hub group");
                            Equal(1, Descendants(groups).OfType<RadioButton>().Count(radio => radio.Checked), "Exactly one movement group is selected");
                            front.Checked = true; Check(axes.Skip(3).All(a => !a.Checked) && axes[0].Checked, "Selecting front deselects all hub axes together");
                            var height = StepControl<NumericUpDown>(form, "stepHeight");
                            var pause = StepControl<NumericUpDown>(form, "stepPause");
                            Equal(10m, height.Minimum, "Minimum stroke"); Equal(200m, height.Maximum, "Maximum stroke");
                            Equal(1m, pause.Minimum, "Minimum pause"); Equal(10m, pause.Maximum, "Maximum pause");
                            var chart = (Chart)typeof(AnalysisForm).GetField("chart", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                            Check(chart.ChartAreas[0].AxisX.ScaleView.Zoomable && chart.ChartAreas[0].AxisY.ScaleView.Zoomable, "Analysis chart zoom is retained");
                            var signals = (CheckBox[])typeof(AnalysisForm).GetField("signals", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                            Check(signals[0].Visible && signals[2].Visible && signals[1].Parent == null && signals[3].Parent == null, "Step response exposes only target and actual signal controls");
                            hub.Checked = true;
                            Equal(5, chart.Series.Count, "Hub group shows one common target and four actual curves");
                            Check(chart.Series.Cast<Series>().All(series => series.ChartType == SeriesChartType.Line && series.BorderDashStyle == ChartDashStyle.Solid), "Step response points are connected with straight solid lines");
                            AssertTargetJumps(chart.Series["stepTarget"]);
                            Check(chart.Series.Cast<Series>().All(series => series.Name == "stepTarget" || series.Name.EndsWith("signal2")), "Step response plots target and actual feedback exclusively");
                            signals[1].Checked = signals[3].Checked = true;
                            Equal(5, chart.Series.Count, "Calculated and ground signals stay excluded even if their hidden controls are checked");
                            var displayAxis4 = StepControl<CheckBox>(form, "stepChartAxis4");
                            var displayAxis6 = StepControl<CheckBox>(form, "stepChartAxis6");
                            displayAxis4.Checked = false;
                            Equal(4, chart.Series.Count, "Hiding axis 4 removes only its actual curve");
                            Check(!chart.Series.Cast<Series>().Any(series => series.Name.StartsWith("axis3signal")), "Axis 4 curves are hidden individually");
                            displayAxis6.Checked = false;
                            Equal(3, chart.Series.Count, "Axis 6 can be hidden independently of axis 4");
                            Check(chart.Series.IndexOf("stepTarget") >= 0, "Common target remains visible independently of the actual-axis masks");
                            StepControl<CheckBox>(form, "stepChartAxis5").Checked = false;
                            StepControl<CheckBox>(form, "stepChartAxis7").Checked = false;
                            Equal(1, chart.Series.Count, "Common target remains when all actual curves are hidden");
                            StepControl<CheckBox>(form, "stepChartAxis5").Checked = true;
                            StepControl<CheckBox>(form, "stepChartAxis7").Checked = true;
                            Check(axes.Skip(3).All(axis => axis.Checked), "Chart visibility does not change the complete hub motion selection");
                            foreach (string name in new[] { "play", "pause", "stop" })
                                Check(((Button)typeof(AnalysisForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form)).Parent == null, "Playback button is absent from response dialog");
                            height.Value = 20; pause.Value = 1;
                            var start = StepControl<Button>(form, "stepStart"); Check(start.Enabled, "Start requires no existing recording");
                            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                            start.PerformClick();
                            StepUiUntil(() => engine.Snapshot().Busy, "Start submits response request over IPC");
                            updateForm(engine.Snapshot()); Check(!start.Enabled && !height.Enabled && !hub.Enabled, "Parameters and start stay locked during response");
                            Check(displayAxis4.Enabled && displayAxis6.Enabled, "Chart visibility remains editable during acquisition");
                            StepUiUntil(() => !engine.Snapshot().Busy, "UI-requested response completes", 12);
                            File.WriteAllText(Path.Combine(dir, "SA_decoy.csv"), csv);
                            File.SetLastWriteTime(Path.Combine(dir, "SA_decoy.csv"), DateTime.Now.AddDays(1));
                            Status completed = ui.Client.Send(new Request { Operation = "status" }).Status;
                            updateForm(completed);
                            StepUiUntil(() => files.Enabled && files.Items.Count == 4 && (string)files.SelectedItem == completed.StepResponseFile, "Exact completed response is automatically selected despite a newer-sorted unrelated file");
                            StepUiUntil(() => ((Sample[])typeof(AnalysisForm).GetField("samples", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form)).Length > 2, "Completed response preview finishes before closing");
                            Sample[] recorded = engine.Recordings.Read((string)files.SelectedItem).ToArray();
                            Check(recorded.Any(sample => Enumerable.Range(3, 4).All(axis => Math.Abs(sample.Target[axis] - 10) < .001)), "All four hub axes still move together when individual chart axes are hidden");
                            displayAxis4.Checked = displayAxis6.Checked = true;
                            Equal(5, chart.Series.Count, "Hidden hub actual curves can be restored after acquisition");
                            front.Checked = true;

                            // Com can finish an entire recording between HMI polls,
                            // or another client can start it. Neither needs a busy edge.
                            engine.Handle(new Request { Operation = "stepresponse.start", Axes = new[] { 1 }, HeightMm = 40, Seconds = 1 });
                            StepUiUntil(() => !engine.Snapshot().Busy, "Com completes a second response without intermediate HMI status updates", 12);
                            Status second = ui.Client.Send(new Request { Operation = "status" }).Status;
                            Check(second.StepResponseFile != completed.StepResponseFile, "Each completed response has its own persistent notification");
                            updateForm(second);
                            StepUiUntil(() => files.Enabled && files.Items.Count == 5 && (string)files.SelectedItem == second.StepResponseFile &&
                                ((Sample[])typeof(AnalysisForm).GetField("samples", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form)).Any(sample => Math.Abs(sample.Target[0] - 20) < .001),
                                "Idle-to-idle completion refreshes the list, selects the exact file and loads its new samples");
                            Check(chart.Series["stepTarget"].Points.Any(point => Math.Abs(point.YValues[0] - 20) < .001), "Completed response data is drawn automatically in the chart");
                            AssertTargetJumps(chart.Series["stepTarget"]);

                            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                            files.SelectedItem = "SA_response.csv";
                            StepUiUntil(() => ((Sample[])typeof(AnalysisForm).GetField("samples", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form)).Length == 2, "User can inspect an older recording after automatic loading");
                            updateForm(second); updateForm(second); Application.DoEvents();
                            Equal("SA_response.csv", (string)files.SelectedItem, "Repeated completion statuses preserve later manual file selection");

                            second.StepResponseFile = "SA_delayed.csv";
                            updateForm(second);
                            StepUiUntil(() => files.Enabled, "Missing completed file leaves the dialog ready for retry");
                            File.WriteAllText(Path.Combine(dir, "SA_delayed.csv"), csv);
                            updateForm(second);
                            StepUiUntil(() => files.Enabled && (string)files.SelectedItem == "SA_delayed.csv", "The same completion status retries successfully when its file becomes available");
                            form.ForceClose();
                        }
                        engine.Handle(new Request { Operation = "stepresponse.close" }); Until(() => !engine.Snapshot().Busy, "Close response backend", 8);
                        engine.Handle(new Request { Operation = "analysis.open" }); ui.Status = engine.Snapshot();
                        using (var analysis = new AnalysisForm(ui))
                        {
                            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                            analysis.Show();
                            var files = (ListBox)typeof(AnalysisForm).GetField("files", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(analysis);
                            StepUiUntil(() => files.Items.Count == 1, "Analysis filters SA recordings");
                            Equal("normal.csv", (string)files.Items[0], "Analysis retains regular recordings");
                            var analysisSignals = (CheckBox[])typeof(AnalysisForm).GetField("signals", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(analysis);
                            Check(analysisSignals.All(signal => signal.Visible), "Regular analysis retains all four signal controls");
                            analysis.ForceClose();
                        }
                    }
                }
            }
            finally { engine.RequestShutdown(); SetStepField(engine, "initialized", false); engine.Dispose(); }
        }
    }
}
