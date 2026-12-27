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
        // Place COM timestamps on the ESP chart's UTC anchor, not relative to
        // reception time: transport latency must not shift one curve against another.
        public static long? PositionOriginUtc(Sample[] samples, ulong newest, long nowUtcUs)
        {
            if (samples.Length == 0) return nowUtcUs;
            Sample anchor = null;
            foreach (Sample sample in samples)
                if (sample.Synchronized && sample.EspUs <= newest && (anchor == null || sample.EspUs > anchor.EspUs)) anchor = sample;
            return anchor == null ? (long?)null : anchor.UtcUs + (long)(newest - anchor.EspUs);
        }
        public static PlotPoint[] PositionPoints(PositionSample[] samples, int axis, long originUtcUs, int seconds)
        {
            var points = new List<PlotPoint>();
            PositionSample previous = null;
            foreach (PositionSample sample in samples) {
                double x = (sample.UtcUs - originUtcUs) / 1000000.0;
                if (x < -seconds || x > 0) continue;
                if (previous != null && (sample.MonotonicUs - previous.MonotonicUs > 150000 ||
                    sample.UtcUs <= previous.UtcUs || Math.Abs((sample.UtcUs - previous.UtcUs) - (sample.MonotonicUs - previous.MonotonicUs)) > 100000))
                    points.Add(new PlotPoint { X = x, Gap = true });
                points.Add(new PlotPoint { X = x, Y = sample.Target[axis - 1] });
                previous = sample;
            }
            return points.ToArray();
        }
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
