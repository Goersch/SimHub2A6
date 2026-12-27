using System;
using System.Collections.Generic;
using System.Threading;

namespace SimHub2SimRig.Accelerometer
{
    // One producer publishes immutable entries. Display readers never lock the
    // serial receiver, even when a reader falls behind a complete ring wrap.
    public sealed class SampleHistory
    {
        sealed class Entry
        {
            public readonly long Sequence;
            public readonly Sample Sample;
            public Entry(long sequence, Sample sample) { Sequence = sequence; Sample = sample; }
        }
        readonly Entry[] entries;
        long written;
        public SampleHistory(int capacity)
        {
            if (capacity < 1) throw new ArgumentOutOfRangeException("capacity");
            entries = new Entry[capacity];
        }
        public void Add(Sample[] samples)
        {
            long next = Interlocked.Read(ref written);
            foreach (Sample sample in samples) {
                Volatile.Write(ref entries[(int)(next % entries.Length)], new Entry(next, sample));
                next++;
            }
            Interlocked.Exchange(ref written, next);
        }
        public Sample[] ReadSince(ref long cursor, out long skipped)
        {
            long end = Interlocked.Read(ref written);
            long start = Math.Max(0, Math.Min(cursor, end));
            long oldest = Math.Max(0, end - entries.Length);
            skipped = Math.Max(0, oldest - start); start = Math.Max(start, oldest);
            var result = new List<Sample>((int)(end - start));
            for (long sequence = start; sequence < end; sequence++) {
                Entry entry = Volatile.Read(ref entries[(int)(sequence % entries.Length)]);
                if (entry != null && entry.Sequence == sequence) result.Add(entry.Sample);
                else skipped++; // Producer overtook this reader; transport data is unaffected.
            }
            cursor = end;
            return result.ToArray();
        }
    }
}
