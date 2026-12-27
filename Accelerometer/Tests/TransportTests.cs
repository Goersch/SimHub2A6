using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SimHub2SimRig.Accelerometer;

namespace AccelerometerTests
{
    public static partial class Tests
    {
        static void TransportAndHistory()
        {
            byte[] stats = Protocol.Payload(w => {
                w.Write(123u); w.Write(17u); w.Write(321u); w.Write(8192u); w.Write(25000u);
                w.Write(44200u); w.Write(1067u); w.Write((byte)1); w.Write((byte)1); w.Write((ushort)3);
                w.Write(10000000000UL); w.Write(2u);
            });
            TransportStatistics value = TransportStatistics.Read(stats);
            Check(value.NativeUsb && value.QueueInPsram && value.QueueUsed == 17 && value.QueuePeak == 321 && value.QueueCapacity == 8192, "Transport statistics preserve queue occupancy and memory type");
            Check(value.MaxSendUs == 25000 && value.TxBytesPerSecond == 44200 && value.TxSamplesPerSecond == 1067 && value.TotalTxBytes == 10000000000UL && value.ShortWrites == 2, "Transport statistics preserve rates, send duration and incomplete frames");
            Throws(() => TransportStatistics.Read(stats.Take(43).ToArray()), "transport_invalid");
            byte[] invalid = (byte[])stats.Clone(); Array.Copy(BitConverter.GetBytes(9000u), 0, invalid, 4, 4);
            Throws(() => TransportStatistics.Read(invalid), "transport_invalid");
            invalid = (byte[])stats.Clone(); invalid[28] = 2;
            Throws(() => TransportStatistics.Read(invalid), "transport_invalid");

            // A second sensor's FIFO can be older than the block's first sample.
            byte[] samples = Protocol.Payload(w => {
                w.Write(1u); w.Write(0u); w.Write((ushort)2); w.Write((ushort)800); w.Write(5000000UL); w.Write(1797120000000000L);
                for (int i = 0; i < 2; i++) {
                    w.Write((byte)i); w.Write((byte)1); w.Write((uint)i); w.Write(i == 0 ? 0 : -1250);
                    w.Write(short.MinValue); w.Write(short.MaxValue); w.Write((short)-1);
                    for (int axis = 0; axis < 6; axis++) w.Write(axis + 0.125f);
                }
            });
            SampleBlock block = SampleBlock.Read(new Packet { Type = PacketType.Samples, Payload = samples });
            Check(block.Samples[1].EspUs == 4998750 && block.Samples[1].UtcUs == 1797119999998750L, "Signed sample deltas preserve independent FIFO timestamps and exact UTC");
            Check(block.Samples.All(s => s.Values[0] == short.MinValue * SampleBlock.RawScale && s.Values[1] == short.MaxValue * SampleBlock.RawScale), "Compact raw channels retain the complete signed Int16 range");
            invalid = (byte[])samples.Clone(); Array.Clear(invalid, 12, 8); Array.Copy(BitConverter.GetBytes(-1), 0, invalid, 34, 4);
            Throws(() => SampleBlock.Read(new Packet { Payload = invalid }), "samples_invalid");
            invalid = (byte[])samples.Clone(); Array.Copy(BitConverter.GetBytes(ulong.MaxValue), 0, invalid, 12, 8); Array.Copy(BitConverter.GetBytes(1), 0, invalid, 34, 4);
            Throws(() => SampleBlock.Read(new Packet { Payload = invalid }), "samples_invalid");

            var history = new SampleHistory(8); long cursor = 0, skipped;
            history.Add(Enumerable.Range(0, 6).Select(i => MakeSample(0, (uint)i, (ulong)i + 1, i)).ToArray());
            Sample[] added = history.ReadSince(ref cursor, out skipped);
            Check(added.Select(s => s.Index).SequenceEqual(Enumerable.Range(0, 6).Select(i => (uint)i)) && skipped == 0, "Display reads only newly published samples");
            Check(history.ReadSince(ref cursor, out skipped).Length == 0 && skipped == 0, "Repeated display reads do not copy old history");
            history.Add(Enumerable.Range(6, 12).Select(i => MakeSample(0, (uint)i, (ulong)i + 1, i)).ToArray());
            added = history.ReadSince(ref cursor, out skipped);
            Check(skipped == 4 && added.Select(s => s.Index).SequenceEqual(Enumerable.Range(10, 8).Select(i => (uint)i)), "A stalled display reports its own bounded-ring skips without changing transport counters");

            // Concurrent readers cannot stall the producer or observe another slot generation.
            history = new SampleHistory(128); cursor = 0; long accounted = 0; uint previous = 0; bool first = true;
            int done = 0;
            Task producer = Task.Run(() => {
                for (int i = 0; i < 50000; i += 32) {
                    int count = Math.Min(32, 50000 - i);
                    history.Add(Enumerable.Range(i, count).Select(n => MakeSample(0, (uint)n, (ulong)n + 1, n)).ToArray());
                    if (i % 1024 == 0) Thread.Yield();
                }
                Volatile.Write(ref done, 1);
            });
            do {
                added = history.ReadSince(ref cursor, out skipped); accounted += added.Length + skipped;
                foreach (Sample sample in added) {
                    Check(first || sample.Index > previous, "Concurrent history entries remain ordered across ring wrap");
                    previous = sample.Index; first = false;
                }
            } while (Volatile.Read(ref done) == 0 || cursor < 50000);
            producer.Wait();
            Check(accounted == 50000 && previous == 49999, "Every produced sample is displayed or explicitly counted as a display-only skip");

            // Decoder accepts maximum frames, concatenation and garbage without growing buffers.
            var decoder = new PacketDecoder(); var packets = new List<Packet>();
            byte[] large = Protocol.Encode(PacketType.TransportStats, 1, new byte[Protocol.MaxPayload]);
            byte[] small = Protocol.Encode(PacketType.TransportStats, 2, stats);
            byte[] stream = Enumerable.Repeat((byte)255, 10000).Concat(large).Concat(small).Concat(large).ToArray();
            decoder.Feed(stream, stream.Length, packets.Add);
            Check(packets.Count == 3 && packets[0].Payload.Length == Protocol.MaxPayload && packets[1].Sequence == 2, "Bounded decoder handles full-size frames and arbitrary boot noise");
        }
    }
}
