using System;
using System.Collections.Generic;
using System.Linq;

namespace SimHub2SimRig.Accelerometer
{
    public sealed class PlotPoint
    {
        public double X, Y;
        public bool Gap;
    }
    public static class ChartData
    {
        // Raw samples remain untouched so repeated zeroing never accumulates offsets.
        // Wait for two seconds of history for every sensor present in the snapshot.
        public static double[][] ZeroingMeans(Sample[] samples, bool filtered = false, bool initialWindow = false)
        {
            if (samples.Length == 0) return null;
            ulong newest = samples.Max(s => s.EspUs);
            if (newest < 2000000) return null;
            ulong start = newest - 2000000;
            var means = new double[4][];
            foreach (var sensor in samples.GroupBy(s => s.Sensor))
            {
                Sample[] recent;
                if (initialWindow)
                {
                    ulong first = sensor.Min(s => s.EspUs);
                    if (!sensor.Any(s => s.EspUs - first >= 2000000)) return null;
                    recent = sensor.Where(s => s.EspUs - first < 2000000).ToArray();
                }
                else
                {
                    if (!sensor.Any(s => s.EspUs <= start)) return null;
                    recent = sensor.Where(s => s.EspUs >= start).ToArray();
                }
                if (recent.Length == 0) return null;
                means[sensor.Key] = Enumerable.Range(0, 3).Select(axis => recent.Average(s => (double)(filtered ? s.FilteredValues[axis] : s.Values[axis]))).ToArray();
            }
            return means;
        }

        // Keep both extrema per time bucket, in chronological order, so a
        // long window does not erase short acceleration peaks.
        public static PlotPoint[] Reduce(Sample[] samples, int sensor, int axis, ulong newest, int seconds, int pixels, bool filtered = false, bool angles = false)
        {
            ulong start = newest > (ulong)seconds * 1000000 ? newest - (ulong)seconds * 1000000 : 0;
            Sample[] visible = samples.Where(s => s.Sensor == sensor && s.EspUs >= start && s.EspUs <= newest).OrderBy(s => s.EspUs).ToArray();
            var points = new List<PlotPoint>();
            if (visible.Length == 0) return points.ToArray();
            Func<Sample, float> value = sample => angles ? sample.Angles[axis] : filtered ? sample.FilteredValues[axis] : sample.Values[axis];
            int buckets = Math.Max(1, pixels / 2), at = 0;
            while (at < visible.Length)
            {
                int first = at, min = at, max = at;
                long bucket = (long)((visible[at].EspUs - start) * (ulong)buckets / ((ulong)seconds * 1000000 + 1));
                bool gap = false;
                while (at < visible.Length && (long)((visible[at].EspUs - start) * (ulong)buckets / ((ulong)seconds * 1000000 + 1)) == bucket)
                {
                    float selected = value(visible[at]);
                    if (selected < value(visible[min])) min = at;
                    if (selected > value(visible[max])) max = at;
                    gap |= (visible[at].Flags & 2) != 0; at++;
                }
                // A missing sensor interval breaks the curve instead of
                // drawing a convincing straight line across absent data.
                if (gap || (first > 0 && visible[first].EspUs - visible[first - 1].EspUs > 50000))
                    points.Add(new PlotPoint { X = ((double)visible[first].EspUs - newest) / 1000000, Gap = true });
                int a = Math.Min(min, max), b = Math.Max(min, max);
                points.Add(new PlotPoint { X = ((double)visible[a].EspUs - newest) / 1000000, Y = value(visible[a]) });
                if (a != b) points.Add(new PlotPoint { X = ((double)visible[b].EspUs - newest) / 1000000, Y = value(visible[b]) });
            }
            return points.ToArray();
        }
    }
}
