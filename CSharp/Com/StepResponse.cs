using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SimHub2SimRig.Shared;

namespace SimHub2SimRig.Com
{
    public sealed partial class Engine
    {
        volatile Recorder stepRecorder;
        volatile string completedStepResponseFile = "";
        double StepOrigin(int axis)
        {
            var c = Config.Axes[axis - 1];
            return c.Zero + Offsets[axis - 1] + (c.Minimum + c.Maximum) / 2;
        }

        void OpenStepResponse()
        {
            if (stepResponse) return;
            EnsureIdle(true);
            if (maintenance || analysis) throw new InvalidOperationException("Close other dialogs first");
            lock (simHubGate)
            lock (MotionGate)
            {
                EnsureIdle(true);
                stepResponse = true; armed = false; SetGame(false);
            }
            StartJob("Step response preparation", Center);
        }

        void StartStepResponse(Request request)
        {
            if (!stepResponse || busy || shutdown) throw new InvalidOperationException("Open idle step response first");
            if (double.IsNaN(request.HeightMm) || double.IsInfinity(request.HeightMm) || request.HeightMm < 10 || request.HeightMm > 200 ||
                double.IsNaN(request.Seconds) || double.IsInfinity(request.Seconds) || request.Seconds < 1 || request.Seconds > 10)
                throw new ArgumentException("Invalid step response height or pause");
            int[] axes = (request.Axes ?? new int[0]).Distinct().OrderBy(a => a).ToArray();
            if (axes.Length == 0 || axes.Any(a => a < 1 || a > 7) || (axes.Any(a => a >= 4) && !new[] { 4, 5, 6, 7 }.All(axes.Contains)))
                throw new ArgumentException("Invalid axis group");
            RequireHomed(axes);
            foreach (int a in axes)
            {
                var axis = Config.Axes[a - 1];
                double origin = StepOrigin(a) - axis.Zero;
                if (origin - request.HeightMm / 2 < axis.Minimum || origin + request.HeightMm / 2 > axis.Maximum)
                    throw new ArgumentException("Step response exceeds axis travel");
            }
            double height = request.HeightMm, pause = request.Seconds;
            StartJob("Step response", () => RunStepResponse(axes, height, pause));
        }

        void RunStepResponse(int[] axes, double height, double pause)
        {
            using (var recording = new Recorder(Config))
            {
                int[] enabled = Config.Enabled();
                var hubs = Config.Axes.Skip(3).ToArray();
                // Use a common physical motion profile even if individual hub
                // configurations differ. Pitch conversion remains per drive.
                var profiles = Config.Axes.Select(c => new SimAxis {
                    Speed = c.Id >= 4 ? hubs.Min(h => h.Speed) : c.Speed,
                    Accel = c.Id >= 4 ? hubs.Max(h => h.Accel) : c.Accel,
                    Decel = c.Id >= 4 ? hubs.Max(h => h.Decel) : c.Decel
                }).ToArray();
                foreach (int a in enabled)
                {
                    var profile = profiles[a - 1];
                    // This recorder describes displacement from the start of the
                    // experiment; the drive commands retain their calibrated origin.
                    recording.Axes[a - 1].Target = recording.Axes[a - 1].Position = Config.Axes[a - 1].Zero;
                    int referenceRpm = (int)(profile.Speed * 60 / Config.Ini.Number("control", "reference_spindle_pitch_mm"));
                    Motion.Parameters(a, referenceRpm, profile.Accel, profile.Decel);
                }
                recording.ReadActual(true); recording.SetRunning(true, "SA_");
                Recorder.ReadActual(true);
                stepRecorder = recording;
                double previous = Timing.Now;
                var actualOrigins = new double[7];
                var sampleGate = new object();
                Exception readFailure = null;
                using (var finished = new CancellationTokenSource())
                using (var ready = new CountdownEvent(Config.Buses.Length))
                {
                    // Each physical bus has its own acquisition worker. No UI,
                    // telemetry interval or artificial delay limits position reads.
                    Task[] readers = Config.Buses.Select(bus => Task.Factory.StartNew(() => {
                        bool first = true;
                        try
                        {
                            while (!finished.IsCancellationRequested && !Stop.IsSet && !OperationStop.IsSet)
                            {
                                foreach (int a in bus.Axes)
                                {
                                    if (finished.IsCancellationRequested || Stop.IsSet || OperationStop.IsSet) break;
                                    double mm = Motion.PositionMm(a);
                                    if (first) actualOrigins[a - 1] = mm;
                                    recording.SetActual(a, mm - actualOrigins[a - 1]);
                                    Recorder.SetActual(a, mm - Config.Axes[a - 1].Zero);
                                }
                                lock (sampleGate)
                                {
                                    double now = Timing.Now;
                                    recording.Tick(now - previous); previous = now;
                                }
                                if (first) { ready.Signal(); first = false; }
                            }
                        }
                        catch (Exception failure) { Interlocked.CompareExchange(ref readFailure, failure, null); finished.Cancel(); }
                        finally { if (first) ready.Signal(); }
                    }, TaskCreationOptions.LongRunning)).ToArray();
                    try
                    {
                        while (!ready.Wait(10)) CheckStepResponse(finished, readFailure);
                        CheckStepResponse(finished, readFailure);
                        foreach (double offset in new[] { height / 2, -height / 2, height / 2, 0.0 })
                        {
                            CheckStepResponse(finished, readFailure);
                            foreach (int a in axes)
                            {
                                var c = Config.Axes[a - 1]; double target = StepOrigin(a) + offset;
                                var profile = profiles[a - 1];
                                int raw = (int)Math.Round((target - c.Zero - Offsets[a - 1] - c.Minimum) / (c.Maximum - c.Minimum) * Config.RawMax);
                                Motion.Position(a, target, false); Previous[a - 1] = target;
                                recording.Stage(a, c.Zero + offset, profile.Accel, profile.Speed, profile.Decel, raw);
                                Recorder.Stage(a, target, profile.Accel, profile.Speed, profile.Decel, raw);
                            }
                            // All setpoints, including all four hub axes, precede
                            // the shared broadcast edge on every physical bus.
                            lock (sampleGate)
                            {
                                DateTime triggeredAt = Motion.TriggerWithTimestamp(axes);
                                recording.Trigger(triggeredAt); Recorder.Trigger();
                            }
                            double deadline = Timing.Now + Config.Ini.Number("control", "axis_wait_timeout_s");
                            double settledAt = 0;
                            while (true)
                            {
                                CheckStepResponse(finished, readFailure);
                                double now = Timing.Now;
                                double[] actual = Recorder.ActualSnapshot();
                                bool reached = axes.All(a => Math.Abs(actual[a - 1] - (StepOrigin(a) + offset - Config.Axes[a - 1].Zero)) <= .1);
                                if (!reached) settledAt = 0;
                                if (settledAt == 0 && reached) settledAt = now;
                                if (settledAt == 0 && now > deadline) throw new TimeoutException("Position timeout");
                                if (settledAt != 0 && now - settledAt >= (offset == 0 ? .1 : pause)) break;
                                // Only the scheduler waits; bus readers continue at
                                // full speed throughout travel and settling pauses.
                                finished.Token.WaitHandle.WaitOne(1);
                            }
                        }
                    }
                    finally
                    {
                        finished.Cancel(); Task.WaitAll(readers);
                        recording.SetRunning(false);
                        completedStepResponseFile = recording.CurrentFile;
                        stepRecorder = null;
                        Recorder.ReadActual(mode == "actual_positions");
                        if (!Stop.IsSet) Center();
                    }
                }
            }
        }

        void CheckStepResponse(CancellationTokenSource finished, Exception failure)
        {
            if (failure != null) throw new InvalidOperationException("Step response acquisition failed: " + failure.Message, failure);
            if (Stop.IsSet || OperationStop.IsSet || finished.IsCancellationRequested) throw new OperationCanceledException();
        }
    }
}
