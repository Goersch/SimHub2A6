using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SimHub2SimRig.Shared;

namespace SimHub2SimRig.Com
{
    public sealed class Recordings
    {
        readonly Configuration config;
        public Recordings(Configuration config) { this.config = config; }
        public string Resolve(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name != Path.GetFileName(name) || !name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Select a CSV file name from SimHubData");
            string dir = Path.GetFullPath(config.PathFor("LOG/SimHubData")) + Path.DirectorySeparatorChar;
            string path = Path.GetFullPath(Path.Combine(dir, name));
            if (!path.StartsWith(dir, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Invalid recording path");
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new ArgumentException("Recording links are not supported");
            return path;
        }
        public string[] Files()
        {
            string dir = config.PathFor("LOG/SimHubData"); Directory.CreateDirectory(dir);
            return Directory.GetFiles(dir, "*.csv").OrderByDescending(p => {
                DateTime date; string n = Path.GetFileNameWithoutExtension(p);
                return n.Length >= 19 && DateTime.TryParseExact(n.Substring(0, 19), "yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out date) ? date : File.GetLastWriteTime(p);
            }).ThenByDescending(p => p, StringComparer.OrdinalIgnoreCase).Select(Path.GetFileName).ToArray();
        }
        static string[] Csv(string line)
        {
            var fields = new List<string>(); var field = new StringBuilder(); bool quoted = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '"') { if (quoted && i + 1 < line.Length && line[i + 1] == '"') { field.Append('"'); i++; } else quoted = !quoted; }
                else if (c == ';' && !quoted) { fields.Add(field.ToString()); field.Clear(); }
                else field.Append(c);
            }
            if (quoted) throw new InvalidDataException("Unterminated CSV quote");
            fields.Add(field.ToString()); return fields.ToArray();
        }
        static double Value(Dictionary<string, string> row, string key, double fallback)
        {
            string raw; double v;
            return row.TryGetValue(key, out raw) && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v) ? v : fallback;
        }
        public IEnumerable<Sample> Read(string name)
        { return Read(name, false); }
        IEnumerable<Sample> Read(string name, bool relativeStart, Action<Sample, double[]> observeActualTimes = null)
        {
            using (var file = new StreamReader(new FileStream(Resolve(name), FileMode.Open, FileAccess.Read, FileShare.ReadWrite), Encoding.UTF8, true))
            {
                string header = file.ReadLine(); if (header == null) yield break;
                string[] keys = Csv(header); string line; DateTime? start = null;
                double[] targetOrigin = null, actualOrigin = new double[7];
                var actualSeen = new bool[7];
                while ((line = file.ReadLine()) != null)
                {
                    string[] fields; try { fields = Csv(line); } catch (InvalidDataException) { continue; }
                    if (fields.Length != keys.Length) continue;
                    var row = new Dictionary<string, string>(); for (int i = 0; i < keys.Length; i++) row[keys[i]] = fields[i];
                    string stamp; DateTime date;
                    if (!row.TryGetValue("Timestamp", out stamp) || !DateTime.TryParse(stamp, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out date)) continue;
                    var sample = new Sample { Target = new double[7], Calculated = new double[7], Actual = new double[7], Ground = new double[7] };
                    bool modern = row.ContainsKey("CalculatedActualPosition1"), valid = true;
                    for (int i = 0; i < 7; i++)
                    {
                        int a = i + 1;
                        sample.Target[i] = Value(row, "TargetPosition" + a, Value(row, "Value" + a, double.NaN) / config.Ini.Int("simhub", "position_max") * 200 - 100);
                        if (double.IsNaN(sample.Target[i])) { valid = false; break; }
                        sample.Calculated[i] = Value(row, (modern ? "CalculatedActualPosition" : "ActualPosition") + a, sample.Target[i]);
                        sample.Actual[i] = modern ? Value(row, "ActualPosition" + a, 0) : 0;
                        sample.Ground[i] = i >= 3 ? Value(row, "GroundDeviation" + a, Value(row, "GroundDistance" + a, 0)) : 0;
                    }
                    if (!valid) continue;
                    if (relativeStart)
                    {
                        if (targetOrigin == null) targetOrigin = (double[])sample.Target.Clone();
                        for (int i = 0; i < 7; i++)
                        {
                            sample.Target[i] -= targetOrigin[i];
                            sample.Calculated[i] -= targetOrigin[i];
                            string actualStamp;
                            bool measured = modern && !double.IsNaN(Value(row, "ActualPosition" + (i + 1), double.NaN)) &&
                                (!row.TryGetValue("ActualPositionTimestamp" + (i + 1), out actualStamp) || !string.IsNullOrWhiteSpace(actualStamp));
                            if (measured)
                            {
                                if (!actualSeen[i]) { actualOrigin[i] = sample.Actual[i]; actualSeen[i] = true; }
                                sample.Actual[i] -= actualOrigin[i];
                            }
                            else sample.Actual[i] = 0;
                        }
                    }
                    if (!start.HasValue) start = date;
                    sample.Seconds = (date - start.Value).TotalSeconds;
                    string targetStamp; DateTime targetDate;
                    if (row.TryGetValue("TargetPositionTimestamp", out targetStamp) && DateTime.TryParse(targetStamp, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out targetDate))
                        sample.TargetSeconds = Math.Max(0, (targetDate - start.Value).TotalSeconds);
                    if (observeActualTimes != null)
                    {
                        var actualTimes = Enumerable.Repeat(double.NaN, 7).ToArray();
                        for (int i = 0; i < 7; i++)
                        {
                            if (!modern || double.IsNaN(Value(row, "ActualPosition" + (i + 1), double.NaN))) continue;
                            string actualStamp; DateTime actualDate;
                            if (!row.TryGetValue("ActualPositionTimestamp" + (i + 1), out actualStamp)) actualTimes[i] = sample.Seconds;
                            else if (DateTime.TryParse(actualStamp, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out actualDate))
                                actualTimes[i] = Math.Max(0, (actualDate - start.Value).TotalSeconds);
                        }
                        observeActualTimes(sample, actualTimes);
                    }
                    yield return sample;
                }
            }
        }
        public Sample[] Preview(string name, int limit = 6000)
        {
            // Bounded memory even for recordings of many hours; retain endpoints.
            var samples = new List<Sample>(); int stride = 1; long index = 0; Sample last = null;
            // Legacy SA files used calibrated coordinates. Normalize their
            // previews without changing stored data or raw playback reads.
            bool stepResponse = !string.IsNullOrEmpty(name) && name.StartsWith("SA_", StringComparison.OrdinalIgnoreCase);
            foreach (Sample s in Read(name, stepResponse))
            {
                last = s;
                if (index++ % stride == 0) samples.Add(s);
                if (samples.Count >= limit * 2) { samples = samples.Where((s2, i) => i % 2 == 0).ToList(); stride *= 2; }
            }
            while (samples.Count > limit - 1) samples = samples.Where((s, i) => i % 2 == 0).ToList();
            if (last != null && (samples.Count == 0 || samples[samples.Count - 1] != last)) samples.Add(last);
            Sample[] result = samples.ToArray();
            if (stepResponse && result.Length > 0) InterpolateStepActual(name, result);
            return result;
        }
        void InterpolateStepActual(string name, Sample[] samples)
        {
            var next = new int[7];
            var previousAt = Enumerable.Repeat(double.NaN, 7).ToArray();
            var previousValue = new double[7];
            // Each bus writes complete CSV rows while the other axes retain
            // their last measurement. Interpolate between fresh per-axis reads,
            // rather than plotting those repeated values as sample-and-hold.
            Action<Sample, double[]> interpolate = (sample, times) => {
                for (int axis = 0; axis < 7; axis++)
                {
                    double time = times[axis], value = sample.Actual[axis];
                    if (double.IsNaN(time) || (!double.IsNaN(previousAt[axis]) && time <= previousAt[axis])) continue;
                    while (next[axis] < samples.Length && samples[next[axis]].Seconds <= time)
                    {
                        double position = value;
                        if (!double.IsNaN(previousAt[axis]))
                        {
                            double fraction = Math.Max(0, Math.Min(1, (samples[next[axis]].Seconds - previousAt[axis]) / (time - previousAt[axis])));
                            position = previousValue[axis] + fraction * (value - previousValue[axis]);
                        }
                        samples[next[axis]++].Actual[axis] = position;
                    }
                    previousAt[axis] = time; previousValue[axis] = value;
                }
            };
            // A second streaming pass uses all acquisitions even when preview
            // points were reduced. Memory remains bounded by the preview limit.
            foreach (Sample source in Read(name, true, interpolate))
                if (source.Seconds >= samples[samples.Length - 1].Seconds && next.All(index => index >= samples.Length)) break;
            for (int axis = 0; axis < 7; axis++)
                while (next[axis] < samples.Length) samples[next[axis]++].Actual[axis] = previousValue[axis];
        }
    }
}
