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
        // Keep both extrema per time bucket, in chronological order, so a
        // long window does not erase short acceleration peaks.
        public static PlotPoint[] Reduce(Sample[] samples, int sensor, int axis, ulong newest, int seconds, int pixels, bool filtered = false, bool angles = false)
        {
            return ReduceVisible(Visible(samples, sensor, newest, seconds), axis, newest, seconds, pixels, filtered, angles);
        }
        public static Sample[] Visible(Sample[] samples, int sensor, ulong newest, int seconds)
        {
            ulong start = newest > (ulong)seconds * 1000000 ? newest - (ulong)seconds * 1000000 : 0;
            return samples.Where(s => s.Sensor == sensor && s.EspUs >= start && s.EspUs <= newest).OrderBy(s => s.EspUs).ToArray();
        }
        public static PlotPoint[] ReduceVisible(Sample[] visible, int axis, ulong newest, int seconds, int pixels, bool filtered = false, bool angles = false)
        {
            ulong start = newest > (ulong)seconds * 1000000 ? newest - (ulong)seconds * 1000000 : 0;
            var points = new List<PlotPoint>();
            if (visible.Length == 0) return points.ToArray();
            Func<Sample, float> value = sample => angles ? sample.Angles[axis] : filtered ? sample.DynamicValues[axis] : sample.Values[axis];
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
                ulong gapLimit = Math.Max(50000UL, visible[first].ExpectedPeriodUs * 3);
                if (gap || (first > 0 && visible[first].EspUs - visible[first - 1].EspUs > gapLimit))
                    points.Add(new PlotPoint { X = ((double)visible[first].EspUs - newest) / 1000000, Gap = true });
                int a = Math.Min(min, max), b = Math.Max(min, max);
                points.Add(new PlotPoint { X = ((double)visible[a].EspUs - newest) / 1000000, Y = value(visible[a]) });
                if (a != b) points.Add(new PlotPoint { X = ((double)visible[b].EspUs - newest) / 1000000, Y = value(visible[b]) });
            }
            return points.ToArray();
        }
    }
}
