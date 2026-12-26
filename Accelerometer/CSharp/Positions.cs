using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using SimHub2SimRig.Shared;

namespace SimHub2SimRig.Accelerometer
{
    public sealed class PositionSample
    {
        public readonly long MonotonicUs, UtcUs;
        public readonly double[] Target;
        public PositionSample(PositionTelemetry values)
        {
            if (values == null || values.UtcUs <= 0 || values.Target == null || values.Target.Length != 7 || values.Target.Any(v => double.IsNaN(v) || double.IsInfinity(v)))
                throw new AcquisitionException("positions_invalid");
            MonotonicUs = ClockSync.MonotonicUs; UtcUs = values.UtcUs; Target = (double[])values.Target.Clone();
        }
    }
    // Independent acquisition thread: IPC never runs on the UI or ESP serial reader.
    public sealed class PositionMonitor : IDisposable
    {
        readonly object gate = new object();
        readonly Queue<PositionSample> history = new Queue<PositionSample>();
        readonly ManualResetEventSlim stop = new ManualResetEventSlim();
        readonly Thread worker;
        int disposed;
        volatile bool available;
        public bool Available { get { return available; } }
        public PositionSample[] Snapshot() { lock (gate) return history.ToArray(); }
        public PositionMonitor(Func<PositionTelemetry> read, Action<PositionSample> record)
        {
            worker = new Thread(() => {
                long next = ClockSync.MonotonicUs;
                while (!stop.IsSet) {
                    try {
                        var sample = new PositionSample(read());
                        lock (gate) {
                            history.Enqueue(sample);
                            while (history.Count > 1220 || (history.Count > 0 && sample.MonotonicUs - history.Peek().MonotonicUs > 61000000)) history.Dequeue();
                        }
                        available = true;
                        if (record != null) record(sample);
                    }
                    catch (Exception) { available = false; }
                    next += 50000;
                    long now = ClockSync.MonotonicUs;
                    if (!available) next = now + 1000000;
                    else if (next < now) next = now + 50000;
                    stop.Wait((int)Math.Max(1, (next - now + 999) / 1000));
                }
            }) { IsBackground = true, Name = "AccelerometerPositions" };
            worker.Start();
        }
        public static PositionTelemetry Read(ComClient client)
        {
            Reply reply = client.Send(new Request { Operation = "positions.snapshot" }, 250);
            return reply != null && reply.Ok ? reply.Positions : null;
        }
        public void Dispose() { if (Interlocked.Exchange(ref disposed, 1) != 0) return; stop.Set(); if (worker.Join(2500)) stop.Dispose(); }
    }
}
