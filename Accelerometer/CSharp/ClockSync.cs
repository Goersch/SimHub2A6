using System;
using System.Diagnostics;

namespace SimHub2SimRig.Accelerometer
{
    public sealed class ClockSync
    {
        public static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        uint nonce;
        long sentMono, sentUtc;
        bool pending;
        public double RoundTripMs { get; private set; }
        public static long MonotonicUs { get { return (long)(Stopwatch.GetTimestamp() * (1000000.0 / Stopwatch.Frequency)); } }
        public static long UtcUs { get { return (DateTime.UtcNow.Ticks - Epoch.Ticks) / 10; } }
        public uint Nonce { get { return nonce; } }
        public byte[] Request()
        {
            nonce++; pending = true; sentUtc = UtcUs; sentMono = MonotonicUs;
            return Protocol.Payload(w => w.Write(nonce));
        }
        public byte[] Reply(byte[] payload, uint bootId, int maxRoundTripMs, int leaseSeconds)
        {
            return ReplyAt(payload, bootId, maxRoundTripMs, leaseSeconds, MonotonicUs);
        }
        public byte[] ReplyAt(byte[] payload, uint bootId, int maxRoundTripMs, int leaseSeconds, long receivedMono)
        {
            if (payload.Length != 20) throw new AcquisitionException("sync_invalid");
            using (var reader = Protocol.Reader(payload))
            {
                uint id = reader.ReadUInt32(); ulong receive = reader.ReadUInt64(), send = reader.ReadUInt64();
                if (!pending || id != nonce) return null;
                pending = false;
                long elapsed = receivedMono - sentMono;
                if (send < receive || send > long.MaxValue || elapsed < 0 || elapsed > maxRoundTripMs * 1000L || send - receive > (ulong)elapsed) return null;
                long roundTrip = elapsed - (long)(send - receive);
                RoundTripMs = roundTrip / 1000.0;
                long utcAtSend = sentUtc + (long)(send - receive) + roundTrip / 2;
                return Protocol.Payload(w => { w.Write(id); w.Write(bootId); w.Write(send); w.Write(utcAtSend); w.Write((uint)leaseSeconds); });
            }
        }
        public long SentMono { get { return sentMono; } }
    }
}
