using System;
using System.Collections.Generic;
using System.IO;

namespace SimHub2SimRig.Accelerometer
{
    public enum PacketType : byte
    {
        HelloRequest = 1, Hello = 2, Start = 3, Stop = 4,
        SyncRequest = 5, SyncReply = 6, SetClock = 7, ClockAck = 8, Samples = 9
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
        public const int MaxPayload = 4096, SampleBytes = 58;
        public static uint Crc(byte[] bytes, int offset, int count)
        {
            uint crc = 0xffffffff;
            for (int i = offset; i < offset + count; i++)
            {
                crc ^= bytes[i];
                for (int b = 0; b < 8; b++) crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb88320u : 0);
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
        readonly List<byte> buffer = new List<byte>();
        public long Rejected { get; private set; }
        public void Feed(byte[] bytes, int count, Action<Packet> receive)
        {
            for (int offset = 0; offset < count; offset++)
            {
                buffer.Add(bytes[offset]);
                while (buffer.Count >= 4 && !(buffer[0] == 65 && buffer[1] == 67 && buffer[2] == 67 && buffer[3] == 52)) buffer.RemoveAt(0);
                if (buffer.Count < 12) continue;
                int length = buffer[6] | buffer[7] << 8;
                if (buffer[4] != 1 || length > Protocol.MaxPayload) { Rejected++; buffer.RemoveAt(0); continue; }
                int total = length + 16;
                if (buffer.Count < total) continue;
                byte[] frame = buffer.ToArray();
                if (BitConverter.ToUInt32(frame, total - 4) != Protocol.Crc(frame, 4, total - 8))
                { Rejected++; buffer.RemoveAt(0); continue; }
                byte[] payload = new byte[length]; Array.Copy(frame, 12, payload, 0, length);
                buffer.RemoveRange(0, total);
                receive(new Packet { Type = (PacketType)frame[5], Sequence = BitConverter.ToUInt32(frame, 8), Payload = payload });
            }
        }
    }

    public sealed class DeviceInfo
    {
        public uint BootId, ConfigurationId;
        public int Rate, BlockSize, SensorMask, Profile;
        public static DeviceInfo Read(byte[] payload)
        {
            if (payload.Length != 16) throw new AcquisitionException("hello_invalid");
            using (var reader = Protocol.Reader(payload))
            {
                var info = new DeviceInfo { BootId = reader.ReadUInt32(), Rate = reader.ReadUInt16(), BlockSize = reader.ReadUInt16(), SensorMask = reader.ReadByte(), Profile = reader.ReadByte() };
                int channels = reader.ReadUInt16(); info.ConfigurationId = reader.ReadUInt32();
                if (channels != 36 || info.Rate < 1 || info.Rate > 1000 || info.BlockSize < 1 || info.BlockSize > 32 || (info.SensorMask & ~15) != 0)
                    throw new AcquisitionException("hello_invalid");
                return info;
            }
        }
    }
    public sealed class Sample
    {
        public uint Index;
        public ulong EspUs;
        public long UtcUs;
        public byte Sensor, Flags;
        public readonly float[] Values = new float[3];
        public readonly float[] FilteredValues = new float[3];
        public readonly float[] Angles = new float[3];
        public bool Synchronized { get { return (Flags & 1) != 0 && UtcUs > 0; } }
    }
    public sealed class SampleBlock
    {
        public uint BootId, Dropped, PacketSequence;
        public int Rate;
        public Sample[] Samples;
        public static SampleBlock Read(Packet packet)
        {
            if (packet.Payload.Length < 12) throw new AcquisitionException("samples_invalid");
            using (var reader = Protocol.Reader(packet.Payload))
            {
                var block = new SampleBlock { BootId = reader.ReadUInt32(), Dropped = reader.ReadUInt32(), PacketSequence = packet.Sequence };
                int count = reader.ReadUInt16(); block.Rate = reader.ReadUInt16();
                if (count < 1 || count > 32 || packet.Payload.Length != 12 + count * Protocol.SampleBytes || block.Rate < 1 || block.Rate > 1000)
                    throw new AcquisitionException("samples_invalid");
                block.Samples = new Sample[count];
                for (int i = 0; i < count; i++)
                {
                    var sample = new Sample { Sensor = reader.ReadByte(), Flags = reader.ReadByte(), Index = reader.ReadUInt32(), EspUs = reader.ReadUInt64(), UtcUs = reader.ReadInt64() };
                    if (sample.Sensor > 3 || (sample.Flags & ~7) != 0 || ((sample.Flags & 1) != 0 ? sample.UtcUs <= 0 || sample.UtcUs > 253402300799999999L : sample.UtcUs != 0))
                        throw new AcquisitionException("samples_invalid");
                    for (int j = 0; j < 3; j++)
                    {
                        float value = reader.ReadSingle(); sample.Values[j] = value;
                        if (float.IsNaN(value) || float.IsInfinity(value)) throw new AcquisitionException("samples_invalid");
                    }
                    for (int j = 0; j < 3; j++)
                    {
                        float value = reader.ReadSingle(); sample.FilteredValues[j] = value;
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
