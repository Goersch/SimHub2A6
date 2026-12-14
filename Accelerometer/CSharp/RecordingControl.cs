using System;
using System.Threading;
using SimHub2SimRig.Shared;

namespace SimHub2SimRig.Accelerometer
{
    public sealed class ComRecordingState
    {
        public readonly bool Available, Recording;
        public readonly string Id;
        public ComRecordingState(bool available = false, bool recording = false, string id = null)
        { Available = available; Recording = recording; Id = id; }
        public static ComRecordingState Read(ComClient client)
        {
            Reply reply = client.Send(new Request { Operation = "recording.status" }, 500);
            if (reply == null || !reply.Ok || reply.Status == null) return new ComRecordingState();
            return new ComRecordingState(true, reply.Status.Recording, reply.Status.ProcessId + ":" + reply.Status.RecordingFile);
        }
    }
    // Poll IPC away from the UI and ESP reader. No motion commands are sent.
    public sealed class ComRecordingMonitor : IDisposable
    {
        readonly ManualResetEventSlim stop = new ManualResetEventSlim();
        readonly Thread worker;
        int disposed;
        ComRecordingState state = new ComRecordingState();
        public ComRecordingState State { get { return Interlocked.CompareExchange(ref state, null, null); } }
        public ComRecordingMonitor(Func<ComRecordingState> read)
        {
            worker = new Thread(() => {
                while (!stop.IsSet) {
                    ComRecordingState next;
                    try { next = read() ?? new ComRecordingState(); }
                    catch (Exception) { next = new ComRecordingState(); }
                    Interlocked.Exchange(ref state, next);
                    stop.Wait(100);
                }
            }) { IsBackground = true, Name = "AccelerometerComRecording" };
            worker.Start();
        }
        public void Dispose() { if (Interlocked.Exchange(ref disposed, 1) != 0) return; stop.Set(); if (worker.Join(2500)) stop.Dispose(); }
    }
    // Manual commands override the current COM segment until the next COM transition.
    public sealed class RecordingControl
    {
        readonly Func<Sample[], bool> zeroBeforeComStart;
        string remote;
        Session current;
        bool pending, owned;
        public bool WaitingForComStart { get { return pending; } }
        public RecordingControl(Func<Sample[], bool> zeroBeforeComStart)
        {
            if (zeroBeforeComStart == null) throw new ArgumentNullException("zeroBeforeComStart");
            this.zeroBeforeComStart = zeroBeforeComStart;
        }
        public void Toggle(Session session)
        {
            pending = owned = false;
            if (session != null) session.SetRecording(!session.Snapshot().RecordingRequested);
        }
        public void Update(Session session, ComRecordingState state)
        {
            if (!state.Available) {
                if (owned && session != null) session.SetRecording(false);
                remote = null; pending = owned = false; current = session; return;
            }
            string next = state.Recording ? state.Id ?? "recording" : "";
            if (remote != next) {
                if (state.Recording) {
                    if (session != null) session.SetRecording(false);
                    pending = true;
                }
                else {
                    if (!string.IsNullOrEmpty(remote) && session != null) session.SetRecording(false);
                    pending = owned = false;
                }
                remote = next;
            }
            if (current != session) { current = session; owned = false; pending = state.Recording; }
            if (pending && session != null) {
                SessionView view = session.Snapshot();
                if (view.Running && view.Streaming && zeroBeforeComStart(view.Samples) && session.SetRecording(true)) {
                    pending = false; owned = true;
                }
            }
        }
    }
}
