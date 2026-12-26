using System;
using System.IO;
using System.Linq;
using SimHub2SimRig.Com;
using SimHub2SimRig.Shared;

namespace SimHub2SimRig.Tests
{
    public static partial class TestProgram
    {
        static void StartupZeroOffset()
        {
            var c = new Configuration(Prepare(root));
            double[] origins = { 0, 12.5, -8, 70, 70, 70, 70 };
            for (int i = 0; i < origins.Length; i++) c.Axes[i].Zero = origins[i];
            int busOpens = 0;
            using (var engine = new Engine(c, true, bus => { busOpens++; throw new Exception("Startup observers must not open a drive bus"); })) {
                for (int i = 0; i < origins.Length; i++) {
                    Near(origins[i], engine.Recorder.Axes[i].Target, "Initial absolute model target uses the configured origin");
                    Near(origins[i], engine.Recorder.Axes[i].Position, "Initial absolute model position uses the configured origin");
                }
                string pipeName = "SimHub2SimRig.ZeroOffsetTest." + Guid.NewGuid().ToString("N");
                using (var observer = new PipeServer(engine, pipeName)) {
                    observer.Start(); var client = new ComClient(pipeName);
                    Status startup = client.Send(new Request { Operation = "status" }).Status;
                    Check(startup.Axes.All(axis => axis.Target == 0 && axis.Calculated == 0 && axis.Actual == 0), "HMI starts with zero-relative positions for all axes before INIT");
                    Check(client.Send(new Request { Operation = "positions.snapshot" }).Positions.Target.All(v => v == 0), "Accelerometer starts with zero-relative targets before INIT");
                    engine.Recorder.SetRunning(true); engine.Recorder.Tick(.025); engine.Recorder.SetRunning(false);
                    Sample first = engine.Recordings.Read(engine.Recorder.CurrentFile).Single();
                    Check(first.Target.All(v => v == 0) && first.Calculated.All(v => v == 0), "First recording row has no artificial negative offset");
                    engine.Recorder.Stage(4, origins[3] + 12.5, 400, 100, 400, 80000); engine.Recorder.Trigger();
                    Status updated = client.Send(new Request { Operation = "status" }).Status;
                    double[] targets = client.Send(new Request { Operation = "positions.snapshot" }).Positions.Target;
                    Near(12.5, updated.Axes[3].Target, "HMI applies the origin exactly once to the first changed target");
                    Near(12.5, targets[3], "Accelerometer applies the origin exactly once to the first changed target");
                    Near(0, updated.Axes[3].Calculated, "Calculated position starts from the calibrated origin when the first target changes");
                    Check(targets.Where((value, i) => i != 3).All(v => v == 0), "Unchanged axes keep neutral targets after the first partial update");
                    Check(!updated.Initialized && !updated.GameRunning && busOpens == 0, "Initializing the model and reading positions never initializes or moves hardware");
                }
            }
        }
        static void RecordingInactivity()
        {
            var c = new Configuration(Prepare(root));
            double now = 100;
            int[] values = Enumerable.Repeat(65535, 7).ToArray();
            using (var recorder = new Recorder(c, () => now))
            {
                recorder.SetRunning(true); recorder.ObserveSimHubPositions(values); recorder.Tick(.025);
                Check(recorder.RecordingStatus().Recording && recorder.RecordingStatus().RecordingFile == recorder.CurrentFile, "Recording observer reports coherent active file identity");
                string first = recorder.CurrentFile;
                now += 10; recorder.ObserveSimHubPositions(values); recorder.Tick(.025);
                Check(recorder.IsRecording, "Exactly ten unchanged seconds still records");
                now += .001;
                recorder.ReadActual(true); recorder.SetActual(1, 12);
                recorder.Stage(1, 25, 400, 100, 400, 80000); recorder.Trigger();
                recorder.ObserveSimHubPositions(values); recorder.Tick(.025);
                Check(!recorder.IsRecording, "Repeated input, feedback and calculated movement do not extend recording");
                string firstPath = c.PathFor("LOG/SimHubData/" + first);
                Equal(3, File.ReadAllLines(firstPath).Length, "Inactivity closes and flushes the CSV before writing another row");
                now += 20; recorder.SetRunning(true); recorder.ObserveSimHubPositions(values); recorder.Tick(.025);
                Check(!recorder.IsRecording, "Repeated START and unchanged packets do not resume an idle recording");
                Equal(1, Directory.GetFiles(c.PathFor("LOG/SimHubData"), "*.csv").Length, "No extra idle files");

                string previous = first;
                for (int axis = 0; axis < 7; axis++)
                {
                    values[axis]++; recorder.ObserveSimHubPositions(values); recorder.Tick(.025);
                    Check(recorder.IsRecording, "One raw unit on axis " + (axis + 1) + " resumes recording");
                    Check(recorder.CurrentFile != previous, "Every resume creates a separate file");
                    previous = recorder.CurrentFile;
                    now += 9.9; recorder.ObserveSimHubPositions(values); recorder.Tick(.025);
                    Check(recorder.IsRecording, "Changed data resets the inactivity deadline");
                    now += .101; recorder.ObserveSimHubPositions(values); recorder.Tick(.025);
                    Check(!recorder.IsRecording, "Every recording pauses again after ten unchanged seconds");
                    Equal(3, File.ReadAllLines(c.PathFor("LOG/SimHubData/" + previous)).Length, "Resumed recording contains its own header and samples");
                }
                Equal(3, File.ReadAllLines(firstPath).Length, "Resuming never appends to the old recording");
                recorder.SetRunning(false); values[0]++; recorder.ObserveSimHubPositions(values); recorder.Tick(.025);
                Check(!recorder.IsRecording, "Data does not resume recording after END");
                recorder.SetRunning(true); recorder.ObserveSimHubPositions(values); recorder.Tick(.025);
                Check(recorder.IsRecording && recorder.CurrentFile != previous, "A new session starts even with the previous session's values");
                recorder.SetRunning(false);
                Check(!recorder.IsRecording, "END immediately stops an active recording");
                Check(!recorder.RecordingStatus().Recording, "Recording observer reports END");
                recorder.SetRunning(true); now += 10.001; recorder.Tick(.025);
                Check(!recorder.IsRecording, "START without position data also times out");
            }
            using (var engine = new Engine(c, true)) {
                // Exercise the real read-only pipe endpoint without INIT or motion.
                string pipeName = "SimHub2SimRig.RecordingTest." + Guid.NewGuid().ToString("N");
                using (var observer = new PipeServer(engine, pipeName)) {
                    observer.Start(); var client = new ComClient(pipeName);
                    Reply idle = client.Send(new Request { Operation = "recording.status" });
                    Check(idle.Ok && !idle.Status.Recording && idle.Status.ProcessId > 0, "Recording status pipe is available before drive initialization");
                    engine.Recorder.SetRunning(true);
                    Reply active = client.Send(new Request { Operation = "recording.status" });
                    Check(active.Ok && active.Status.Recording && active.Status.RecordingFile == engine.Recorder.CurrentFile, "Recording status pipe exposes active COM file");
                    engine.Recorder.SetRunning(false);
                    Check(!client.Send(new Request { Operation = "recording.status" }).Status.Recording, "Recording status pipe reports stopped COM recording");
                    for (int axis = 1; axis <= 7; axis++) engine.Recorder.Stage(axis, c.Axes[axis - 1].Zero + axis * 2.5, 1, 1, 1, 0);
                    engine.Recorder.Trigger();
                    // Telemetry must not wait on drive operations or the recorder's motion gate.
                    lock (engine.MotionGate) lock (engine.Recorder.Gate) {
                        var read = System.Threading.Tasks.Task.Run(() => client.Send(new Request { Operation = "positions.snapshot" }, 500));
                        Check(read.Wait(1000), "Position observer responds while motion gates are held");
                        Reply positions = read.Result;
                        Check(positions.Ok && positions.Positions.UtcUs > 0 && positions.Positions.Target.SequenceEqual(Enumerable.Range(1, 7).Select(a => a * 2.5)), "Position observer returns all seven committed targets in zero-relative mm");
                        positions.Positions.Target[0] = 999;
                    }
                    Check(client.Send(new Request { Operation = "positions.snapshot" }).Positions.Target[0] == 2.5, "IPC position arrays do not expose mutable recorder state");
                    Check(!engine.Snapshot().Initialized && !engine.Snapshot().GameRunning, "Observing recordings never initializes or starts motion");
                }
            }
        }
    }
}
