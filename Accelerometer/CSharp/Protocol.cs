using System;
using System.Collections.Generic;
using System.IO;

namespace SimHub2SimRig.Accelerometer
{
    public enum PacketType : byte
    {
        HelloRequest = 1, Hello = 2, Start = 3, Stop = 4,
        SyncRequest = 5, SyncReply = 6, SetClock = 7, ClockAck = 8, Samples = 9, TransportStats = 10
    }

    public sealed class AcquisitionException : Exception
    {
        public readonly string Code;
        public AcquisitionException(string code) : base(code) { Code = code; }
        public AcquisitionException(string code, Exception detail) : base(code, detail) { Code = code; }
    }

    public sealed class Packet
    {
        public PacketType Type;
        public uint Sequence;
        public byte[] Payload;
    }

    public static class Protocol
    {
        public const int MaxPayload = 4096, SampleBytes = 40, BlockHeaderBytes = 28;
        static readonly uint[] crcTable = CreateCrcTable();
        static uint[] CreateCrcTable()
        {
            var table = new uint[256];
            for (uint i = 0; i < table.Length; i++) {
                uint value = i;
                for (int bit = 0; bit < 8; bit++) value = (value >> 1) ^ ((value & 1) != 0 ? 0xedb88320u : 0);
                table[i] = value;
            }
            return table;
        }
        public static uint Crc(byte[] bytes, int offset, int count)
        {
            uint crc = 0xffffffff;
            for (int i = offset; i < offset + count; i++)
            {
                crc = (crc >> 8) ^ crcTable[(crc ^ bytes[i]) & 255];
            }
            return ~crc;
        }
        public static byte[] Payload(Action<BinaryWriter> write)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream)) { write(writer); writer.Flush(); return stream.ToArray(); }
        }
        public static byte[] Encode(PacketType type, uint sequence, byte[] payload)
        {
            if (payload.Length > MaxPayload) throw new AcquisitionException("packet_size");
            byte[] frame = Payload(w => {
                w.Write(new byte[] { 65, 67, 67, 52 }); w.Write((byte)1); w.Write((byte)type);
                w.Write((ushort)payload.Length); w.Write(sequence); w.Write(payload);
            });
            uint crc = Crc(frame, 4, frame.Length - 4);
            return Payload(w => { w.Write(frame); w.Write(crc); });
        }
        public static BinaryReader Reader(byte[] payload) { return new BinaryReader(new MemoryStream(payload, false)); }
    }

    // A bounded streaming decoder: USB boot text, partial reads and damaged packets
    // are discarded until the next complete, CRC-checked ACC4 frame.
    public sealed class PacketDecoder
    {
        readonly byte[] buffer = new byte[Protocol.MaxPayload + 16];
        int start, end;
        public long Rejected { get; private set; }
        public void Feed(byte[] bytes, int count, Action<Packet> receive)
        {
            for (int offset = 0; offset < count; offset++) {
                if (end == buffer.Length) {
                    Buffer.BlockCopy(buffer, start, buffer, 0, end - start);
                    end -= start; start = 0;
                }
                buffer[end++] = bytes[offset];
                while (end - start >= 4) {
                    if (buffer[start] != 65 || buffer[start + 1] != 67 || buffer[start + 2] != 67 || buffer[start + 3] != 52) { start++; continue; }
                    if (end - start < 12) break;
                    int length = buffer[start + 6] | buffer[start + 7] << 8;
                    if (buffer[start + 4] != 1 || length > Protocol.MaxPayload) { Rejected++; start++; continue; }
                    int total = length + 16;
                    if (end - start < total) break;
                    if (BitConverter.ToUInt32(buffer, start + total - 4) != Protocol.Crc(buffer, start + 4, total - 8)) { Rejected++; start++; continue; }
                    var payload = new byte[length]; Buffer.BlockCopy(buffer, start + 12, payload, 0, length);
                    var packet = new Packet { Type = (PacketType)buffer[start + 5], Sequence = BitConverter.ToUInt32(buffer, start + 8), Payload = payload };
                    start += total;
                    receive(packet);
                }
                if (start == end) start = end = 0;
            }
        }
    }

    public sealed class DeviceInfo
    {
        public uint BootId, ConfigurationId;
        public int Rate, BlockSize, SensorMask, Profile, RecordIntervalSamples;
        public bool NativeUsb, QueueInPsram;
        public uint Baud;
        public static DeviceInfo Read(byte[] payload)
        {
            if (payload.Length == 16 || payload.Length == 18) throw new AcquisitionException("profile_invalid");
            if (payload.Length != 24) throw new AcquisitionException("hello_invalid");
            using (var reader = Protocol.Reader(payload))
            {
                var info = new DeviceInfo { BootId = reader.ReadUInt32(), Rate = reader.ReadUInt16(), BlockSize = reader.ReadUInt16(), SensorMask = reader.ReadByte(), Profile = reader.ReadByte() };
                int channels = reader.ReadUInt16(); info.ConfigurationId = reader.ReadUInt32();
                info.RecordIntervalSamples = reader.ReadUInt16();
                byte link = reader.ReadByte(), memory = reader.ReadByte(); info.Baud = reader.ReadUInt32();
                info.NativeUsb = link == 1; info.QueueInPsram = memory == 1;
                if (link > 1 || memory > 1 || info.Baud == 0 || channels != 36 || info.Rate < 1 || info.Rate > 1000 || info.BlockSize < 1 || info.BlockSize > 32 || (info.SensorMask & ~15) != 0 || info.RecordIntervalSamples < 1 || info.RecordIntervalSamples > 1000)
                    throw new AcquisitionException("hello_invalid");
                return info;
            }
        }
    }
    public sealed class TransportStatistics
    {
        public uint BootId, QueueUsed, QueuePeak, QueueCapacity, MaxSendUs, TxBytesPerSecond, TxSamplesPerSecond, ShortWrites;
        public ulong TotalTxBytes;
        public int RecordIntervalSamples;
        public bool NativeUsb, QueueInPsram;
        public static TransportStatistics Read(byte[] payload)
        {
            if (payload.Length != 44) throw new AcquisitionException("transport_invalid");
            using (var r = Protocol.Reader(payload)) {
                var value = new TransportStatistics { BootId = r.ReadUInt32(), QueueUsed = r.ReadUInt32(), QueuePeak = r.ReadUInt32(), QueueCapacity = r.ReadUInt32(), MaxSendUs = r.ReadUInt32(), TxBytesPerSecond = r.ReadUInt32(), TxSamplesPerSecond = r.ReadUInt32() };
                byte link = r.ReadByte(), memory = r.ReadByte(); value.NativeUsb = link == 1; value.QueueInPsram = memory == 1;
                value.RecordIntervalSamples = r.ReadUInt16(); value.TotalTxBytes = r.ReadUInt64(); value.ShortWrites = r.ReadUInt32();
                if (link > 1 || memory > 1 || value.QueueCapacity < 1 || value.QueueCapacity > 65536 || value.QueueUsed > value.QueuePeak || value.QueuePeak > value.QueueCapacity || value.RecordIntervalSamples < 1 || value.RecordIntervalSamples > 1000)
                    throw new AcquisitionException("transport_invalid");
                return value;
            }
        }
    }
    public sealed class Sample
    {
        public uint Index;
        public ulong EspUs;
        public ulong ExpectedPeriodUs;
        public long UtcUs;
        public byte Sensor, Flags;
        public readonly float[] Values = new float[3];
        public readonly float[] DynamicValues = new float[3];
        public readonly float[] Angles = new float[3];
        public bool Synchronized { get { return (Flags & 1) != 0 && UtcUs > 0; } }
    }
    public sealed class SampleBlock
    {
        public const float RawScale = 0.0039f * 9.80665f;
        public uint BootId, Dropped, PacketSequence;
        public int Rate;
        public Sample[] Samples;
        public static SampleBlock Read(Packet packet)
        {
            if (packet.Payload.Length < Protocol.BlockHeaderBytes) throw new AcquisitionException("samples_invalid");
            using (var reader = Protocol.Reader(packet.Payload))
            {
                var block = new SampleBlock { BootId = reader.ReadUInt32(), Dropped = reader.ReadUInt32(), PacketSequence = packet.Sequence };
                int count = reader.ReadUInt16(); block.Rate = reader.ReadUInt16();
                if (count < 1 || count > 32 || packet.Payload.Length != Protocol.BlockHeaderBytes + count * Protocol.SampleBytes || block.Rate < 1 || block.Rate > 1000)
                    throw new AcquisitionException("samples_invalid");
                ulong baseEsp = reader.ReadUInt64(); long baseUtc = reader.ReadInt64();
                if (baseUtc < 0 || baseUtc > 253402300799999999L) throw new AcquisitionException("samples_invalid");
                block.Samples = new Sample[count];
                for (int i = 0; i < count; i++)
                {
                    var sample = new Sample { Sensor = reader.ReadByte(), Flags = reader.ReadByte(), Index = reader.ReadUInt32() };
                    int delta = reader.ReadInt32();
                    if ((delta >= 0 && baseEsp > ulong.MaxValue - (ulong)delta) || (delta < 0 && baseEsp < (ulong)-(long)delta)) throw new AcquisitionException("samples_invalid");
                    sample.EspUs = delta >= 0 ? baseEsp + (ulong)delta : baseEsp - (ulong)-(long)delta;
                    if (((sample.Flags & 1) != 0) != (baseUtc > 0)) throw new AcquisitionException("samples_invalid");
                    sample.UtcUs = baseUtc > 0 ? baseUtc + delta : 0;
                    if (sample.Sensor > 3 || (sample.Flags & ~7) != 0 || ((sample.Flags & 1) != 0 ? sample.UtcUs <= 0 || sample.UtcUs > 253402300799999999L : sample.UtcUs != 0))
                        throw new AcquisitionException("samples_invalid");
                    for (int j = 0; j < 3; j++)
                    {
                        float value = reader.ReadInt16() * RawScale; sample.Values[j] = value;
                        if (float.IsNaN(value) || float.IsInfinity(value)) throw new AcquisitionException("samples_invalid");
                    }
                    for (int j = 0; j < 3; j++)
                    {
                        float value = reader.ReadSingle(); sample.DynamicValues[j] = value;
                        if (float.IsNaN(value) || float.IsInfinity(value)) throw new AcquisitionException("samples_invalid");
                    }
                    for (int j = 0; j < 3; j++)
                    {
                        float value = reader.ReadSingle(); sample.Angles[j] = value;
                        if (float.IsNaN(value) || float.IsInfinity(value)) throw new AcquisitionException("samples_invalid");
                    }
                    if (i > 0 && unchecked(sample.Index - block.Samples[i - 1].Index) == 0)
                        throw new AcquisitionException("samples_invalid");
                    block.Samples[i] = sample;
                }
                return block;
            }
        }
    }
}
