using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace SimHub2SimRig.Accelerometer
{
    public sealed class SessionView
    {
        public DeviceInfo Device;
        public Sample[] Samples;
        public long Received, Missing, Rejected, Overruns;
        public uint DeviceDropped;
        public TransportStatistics Transport;
        public double ReceiveBytesPerSecond, ReceiveSamplesPerSecond;
        public bool Running, Synchronized, Streaming, Recording, RecordingRequested;
        public double RoundTripMs;
        public string FilePath;
        public Exception Error;
    }
    public sealed class Session : IDisposable
    {
        readonly Settings settings;
        readonly ITransport port;
        readonly object gate = new object();
        readonly SampleHistory history = new SampleHistory(4 * 1000 * 61);
        readonly PacketDecoder decoder = new PacketDecoder();
        readonly ClockSync sync = new ClockSync();
        readonly Thread worker;
        readonly SessionView view = new SessionView();
        volatile bool stopping;
        CsvLog log;
        readonly ConcurrentQueue<bool> recordingCommands = new ConcurrentQueue<bool>();
        uint outgoing, lastIndex, ackNonce;
        readonly ulong[] lastSensorUs = new ulong[4];
        bool haveIndex, haveDevice, streaming;
        long lastSyncRequest, lastAck, lastPacket, lastSample, started;
        long rateStarted, rateBytes, rateSamples;
        public Session(Settings settings, string portName)
            : this(settings, new SerialTransport(portName, settings.Baud)) { }
        public Session(Settings settings, ITransport transport)
        {
            this.settings = settings;
            port = transport;
            worker = new Thread(ReadLoop) { IsBackground = true, Name = "AccelerometerSerial" };
        }
        public void Start() { lock (gate) view.Running = true; worker.Start(); }
        public void RecordPositions(PositionSample sample)
        {
            lock (gate) {
                if (!view.RecordingRequested || log == null || stopping) return;
                try { log.AddPositions(sample); }
                catch (Exception error) { view.Error = error; stopping = true; }
            }
        }
        public bool SetRecording(bool enabled)
        {
            lock (gate) {
                if (enabled && (!view.Running || !view.Streaming || stopping)) return false;
                if (view.RecordingRequested != enabled) {
                    view.RecordingRequested = enabled; recordingCommands.Enqueue(enabled);
                }
                return true;
            }
        }
        void UpdateRecording()
        {
            bool enabled;
            while (recordingCommands.TryDequeue(out enabled)) {
                if (enabled && log == null) {
                    CsvLog startedLog = new CsvLog(settings.Root);
                    lock (gate) { log = startedLog; view.FilePath = log.FilePath; view.Recording = true; }
                }
                else if (!enabled && log != null) {
                    CsvLog finished;
                    lock (gate) { finished = log; log = null; }
                    finished.Dispose();
                    lock (gate) view.Recording = false;
                }
            }
        }
        void Send(PacketType type, byte[] payload)
        {
            byte[] frame = Protocol.Encode(type, outgoing++, payload); port.Write(frame, 0, frame.Length);
        }
        void ReadLoop()
        {
            try
            {
                port.Open(); started = lastPacket = rateStarted = ClockSync.MonotonicUs;
                Send(PacketType.HelloRequest, new byte[0]);
                byte[] bytes = new byte[8192]; long lastHello = started;
                while (!stopping)
                {
                    int count = 0;
                    try { count = port.Read(bytes, 0, bytes.Length); }
                    catch (TimeoutException) { }
                    rateBytes += count;
                    UpdateRecording();
                    if (count > 0) decoder.Feed(bytes, count, Receive);
                    long now = ClockSync.MonotonicUs;
                    if (now - rateStarted >= 1000000) {
                        double seconds = (now - rateStarted) / 1000000.0;
                        lock (gate) { view.ReceiveBytesPerSecond = rateBytes / seconds; view.ReceiveSamplesPerSecond = rateSamples / seconds; }
                        rateBytes = rateSamples = 0; rateStarted = now;
                    }
                    if (log != null && log.Failure != null) throw new AcquisitionException("log_write_failed", log.Failure);
                    if (now - lastPacket > 5000000) throw new AcquisitionException("device_timeout");
                    if (streaming && now - lastSample > 5000000) throw new AcquisitionException("samples_timeout");
                    if (!haveDevice && now - lastHello >= 1000000) { Send(PacketType.HelloRequest, new byte[0]); lastHello = now; }
                    if (haveDevice && now - lastSyncRequest >= (lastAck == 0 || ackNonce != sync.Nonce ? 1000000 : settings.SyncSeconds * 1000000L))
                    { Send(PacketType.SyncRequest, sync.Request()); lastSyncRequest = now; }
                    if (haveDevice && lastAck == 0 && now - started > 10000000) throw new AcquisitionException("sync_timeout");
                    lock (gate) { view.Rejected = decoder.Rejected; view.Synchronized = lastAck != 0 && now - lastAck <= settings.SyncSeconds * 3000000L; }
                }
            }
            catch (Exception error) { if (!stopping) lock (gate) view.Error = error; }
            finally
            {
                try { if (port.IsOpen) { Send(PacketType.Stop, new byte[0]); port.Close(); } }
                catch (Exception error) { lock (gate) if (view.Error == null) view.Error = error; }
                CsvLog finished;
                lock (gate) { finished = log; log = null; }
                if (finished != null)
                    try { finished.Dispose(); }
                    catch (Exception error) { lock (gate) if (view.Error == null) view.Error = error; }
                lock (gate) { view.Running = false; view.Streaming = false; view.Synchronized = false; view.Recording = view.RecordingRequested = false; }
            }
        }
        void Receive(Packet packet)
        {
            long now = ClockSync.MonotonicUs;
            if (packet.Type == PacketType.Hello)
            {
                DeviceInfo device = DeviceInfo.Read(packet.Payload);
                if (device.Profile != 4 || device.ConfigurationId != 0xAD340005u) throw new AcquisitionException("profile_invalid");
                if (haveDevice && device.BootId != view.Device.BootId) throw new AcquisitionException("device_restarted");
                if (!haveDevice)
                {
                    if (device.SensorMask == 0) throw new AcquisitionException("no_sensors");
                    haveDevice = true; lock (gate) view.Device = device;
                    Send(PacketType.SyncRequest, sync.Request()); lastSyncRequest = now;
                }
                else lock (gate) view.Device = device;
                lastPacket = now;
            }
            else if (haveDevice && packet.Type == PacketType.SyncReply)
            {
                byte[] adjustment = sync.Reply(packet.Payload, view.Device.BootId, settings.MaxRoundTripMs, settings.SyncSeconds * 3);
                if (adjustment != null) Send(PacketType.SetClock, adjustment);
                lastPacket = now;
            }
            else if (haveDevice && packet.Type == PacketType.ClockAck)
            {
                if (packet.Payload.Length != 8) throw new AcquisitionException("sync_invalid");
                using (var reader = Protocol.Reader(packet.Payload))
                {
                    if (reader.ReadUInt32() != sync.Nonce || reader.ReadUInt32() != view.Device.BootId) return;
                }
                ackNonce = sync.Nonce; lastAck = lastPacket = now;
                lock (gate) view.RoundTripMs = sync.RoundTripMs;
                if (!streaming) { Send(PacketType.Start, new byte[0]); streaming = true; lastSample = now; }
            }
            else if (haveDevice && packet.Type == PacketType.TransportStats) {
                TransportStatistics transport = TransportStatistics.Read(packet.Payload);
                if (transport.BootId != view.Device.BootId) throw new AcquisitionException("device_restarted");
                lock (gate) view.Transport = transport;
                lastPacket = now;
            }
            else if (haveDevice && packet.Type == PacketType.Samples)
            {
                SampleBlock block = SampleBlock.Read(packet);
                if (block.BootId != view.Device.BootId) throw new AcquisitionException("device_restarted");
                if (!streaming || block.Rate != view.Device.Rate || block.Samples.Length > view.Device.BlockSize)
                    throw new AcquisitionException("samples_invalid");
                lock (gate)
                {
                    foreach (Sample sample in block.Samples)
                    {
                        sample.ExpectedPeriodUs = (ulong)view.Device.RecordIntervalSamples * 1000000 / (ulong)view.Device.Rate;
                        if (haveIndex)
                        {
                            uint distance = unchecked(sample.Index - lastIndex);
                            if (distance == 0 || distance > 0x7fffffffu) throw new AcquisitionException("sample_order");
                            view.Missing += distance - 1;
                        }
                        haveIndex = true; lastIndex = sample.Index;
                        if (sample.EspUs <= lastSensorUs[sample.Sensor]) throw new AcquisitionException("sample_order");
                        lastSensorUs[sample.Sensor] = sample.EspUs;
                        view.Received++; if ((sample.Flags & 2) != 0) view.Overruns++;
                    }
                    view.DeviceDropped = block.Dropped; view.Streaming = true;
                }
                history.Add(block.Samples);
                rateSamples += block.Samples.Length;
                if (log != null) log.Add(block);
                lastSample = lastPacket = now;
            }
        }
        public Sample[] ReadSamples(ref long cursor, out long skipped) { return history.ReadSince(ref cursor, out skipped); }
        public SessionView Snapshot(bool includeSamples = true)
        {
            SessionView snapshot;
            lock (gate) snapshot = new SessionView {
                Device = view.Device, Received = view.Received, Missing = view.Missing, Rejected = view.Rejected, Overruns = view.Overruns,
                DeviceDropped = view.DeviceDropped, Running = view.Running, Streaming = view.Streaming, Synchronized = view.Synchronized,
                Recording = view.Recording, RecordingRequested = view.RecordingRequested,
                RoundTripMs = view.RoundTripMs, FilePath = view.FilePath, Error = view.Error, Transport = view.Transport,
                ReceiveBytesPerSecond = view.ReceiveBytesPerSecond, ReceiveSamplesPerSecond = view.ReceiveSamplesPerSecond
            };
            long cursor = 0, skipped;
            // Legacy callers may request a full history, but no receiver lock is held while copying.
            snapshot.Samples = includeSamples ? history.ReadSince(ref cursor, out skipped) : new Sample[0];
            return snapshot;
        }
        public void Dispose()
        {
            stopping = true;
            if (worker.IsAlive && !worker.Join(7000)) throw new AcquisitionException("disconnect_timeout");
            port.Dispose();
        }
    }
}
