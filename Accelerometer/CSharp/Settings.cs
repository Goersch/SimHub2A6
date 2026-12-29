using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SimHub2SimRig.Shared;

namespace SimHub2SimRig.Accelerometer
{
    public sealed class Settings
    {
        public readonly string Root, Cli, Fqbn;
        public string Port { get; private set; }
        public decimal Max { get; private set; }
        public decimal MaxMax { get; private set; }
        int[] chartAxes;
        public int[] ChartAxes { get { return (int[])chartAxes.Clone(); } }
        public const decimal ThresholdLimit = 10000;
        public readonly int Baud, SyncSeconds, MaxRoundTripMs, WindowSeconds, RefreshMs;
        public void SaveThresholds(decimal max, decimal maxmax)
        {
            if (!ValidThreshold(max) || !ValidThreshold(maxmax))
                throw new AcquisitionException("settings_invalid");
            SaveUi(new[] { "max", "maxmax", "threshold_unit" }, new[] { max.ToString("0", CultureInfo.InvariantCulture), maxmax.ToString("0", CultureInfo.InvariantCulture), "mm/s2" });
            Max = max; MaxMax = maxmax;
        }
        static bool ValidThreshold(decimal value) { return value >= 0 && value <= ThresholdLimit && value == decimal.Truncate(value); }
        static decimal LegacyThreshold(decimal value) { return decimal.Round(Math.Min(value, ThresholdLimit / 1000m) * 1000m, 0, MidpointRounding.AwayFromZero); }
        public void SaveChartAxes(int[] axes)
        {
            if (axes == null || axes.Length != 4 || axes.Any(a => a < 1 || a > 7) || axes.Distinct().Count() != 4)
                throw new AcquisitionException("settings_invalid");
            SaveUi(Enumerable.Range(0, 4).Select(i => "chart_" + CsvLog.SensorCode(i).ToLowerInvariant() + "_axes").ToArray(), axes.Select(a => a.ToString(CultureInfo.InvariantCulture)).ToArray());
            chartAxes = (int[])axes.Clone();
        }
        void SaveUi(string[] keys, string[] values)
        {
            string path = Path.Combine(Root, "INI", "Accelerometer.ini");
            var lines = new List<string>(File.ReadAllLines(path));
            int start = lines.FindIndex(line => line.Trim().Equals("[ui]", StringComparison.OrdinalIgnoreCase));
            if (start < 0) throw new AcquisitionException("settings_invalid");
            int end = start + 1;
            while (end < lines.Count && !lines[end].TrimStart().StartsWith("[")) end++;
            for (int k = 0; k < keys.Length; k++) {
                int at = lines.FindIndex(start + 1, end - start - 1, line => Regex.IsMatch(line, @"^\s*" + keys[k] + @"\s*=", RegexOptions.IgnoreCase));
                string entry = keys[k] + " = " + values[k];
                if (at >= 0) lines[at] = entry;
                else { lines.Insert(end, entry); end++; }
            }
            File.WriteAllLines(path, lines);
        }
        public void SavePort(string portName)
        {
            if (!Regex.IsMatch(portName, @"^COM[0-9]+$", RegexOptions.IgnoreCase)) throw new AcquisitionException("select_port");
            string path = Path.Combine(Root, "INI", "Accelerometer.ini");
            string section = "";
            string[] lines = File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++) {
                string line = lines[i].Trim();
                if (line.StartsWith("[") && line.EndsWith("]")) section = line.Substring(1, line.Length - 2);
                else if (section.Equals("serial", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(line, @"^port\s*=", RegexOptions.IgnoreCase)) {
                    lines[i] = "port = " + portName;
                    File.WriteAllLines(path, lines);
                    Port = portName;
                    return;
                }
            }
            throw new AcquisitionException("settings_invalid");
        }
        public Settings(string root)
        {
            Root = Path.GetFullPath(root);
            IniConfigurationFiles.EnsureLocal(Root, "Accelerometer.ini");
            var ini = new Ini(Path.Combine(Root, "INI", "Accelerometer.ini"));
            Baud = ini.Int("serial", "baud"); Port = ini.Get("serial", "port");
            SyncSeconds = ini.Int("clock", "sync_interval_s"); MaxRoundTripMs = ini.Int("clock", "max_round_trip_ms");
            Cli = ini.Get("firmware", "arduino_cli"); Fqbn = ini.Get("firmware", "fqbn");
            WindowSeconds = ini.Int("ui", "window_s"); RefreshMs = ini.Int("ui", "refresh_ms");
            string thresholdUnit = ini.Has("ui", "threshold_unit") ? ini.Get("ui", "threshold_unit") : "m/s2";
            bool legacyThresholds = thresholdUnit == "m/s2";
            if (!legacyThresholds && thresholdUnit != "mm/s2") throw new AcquisitionException("settings_invalid");
            decimal max, maxmax;
            if (!decimal.TryParse(ini.Has("ui", "max") ? ini.Get("ui", "max") : legacyThresholds ? "10" : "10000", NumberStyles.Float, CultureInfo.InvariantCulture, out max) ||
                !decimal.TryParse(ini.Has("ui", "maxmax") ? ini.Get("ui", "maxmax") : legacyThresholds ? "20" : "10000", NumberStyles.Float, CultureInfo.InvariantCulture, out maxmax) ||
                max < 0 || maxmax < 0)
                throw new AcquisitionException("settings_invalid");
            if (legacyThresholds) { max = LegacyThreshold(max); maxmax = LegacyThreshold(maxmax); }
            if (!ValidThreshold(max) || !ValidThreshold(maxmax)) throw new AcquisitionException("settings_invalid");
            Max = max; MaxMax = maxmax;
            int[] defaults = { 4, 5, 7, 6 };
            chartAxes = new int[4];
            for (int sensor = 0; sensor < 4; sensor++) {
                string key = "chart_" + CsvLog.SensorCode(sensor).ToLowerInvariant() + "_axes";
                string value = ini.Has("ui", key) ? ini.Get("ui", key) : defaults[sensor].ToString(CultureInfo.InvariantCulture);
                var selected = new List<int>();
                foreach (string part in value.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) {
                    int axis;
                    if (!int.TryParse(part.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out axis) || axis < 1 || axis > 7 || selected.Contains(axis))
                        throw new AcquisitionException("settings_invalid");
                    selected.Add(axis);
                }
                // Accept previous list settings, retaining one unused axis per chart.
                chartAxes[sensor] = selected.FirstOrDefault(a => !chartAxes.Contains(a));
                if (chartAxes[sensor] == 0)
                    chartAxes[sensor] = !chartAxes.Contains(defaults[sensor]) ? defaults[sensor] : Enumerable.Range(1, 7).First(a => !chartAxes.Contains(a));
            }
            if (Baud < 115200 || Baud > 2000000 || SyncSeconds < 5 || SyncSeconds > 300 || MaxRoundTripMs < 1 || MaxRoundTripMs > 1000 || WindowSeconds < 1 || WindowSeconds > 60 || RefreshMs < 50 || RefreshMs > 1000)
                throw new AcquisitionException("settings_invalid");
            if (legacyThresholds) SaveThresholds(Max, MaxMax);
        }
    }
    public sealed class Language
    {
        readonly Ini ini;
        public Language(string root) { ini = new Ini(Path.Combine(root, "INI", "Language.ini")); }
        public string T(string key) { return ini.Get("Accelerometer", key); }
        public string AxisName(int axis)
        {
            switch (axis) {
                case 1: return T("position_front");
                case 2: return T("position_center");
                case 3: return T("position_rear");
                case 4: return T("position_front_left");
                case 5: return T("position_front_right");
                case 6: return T("position_rear_right");
                case 7: return T("position_rear_left");
                default: throw new ArgumentOutOfRangeException("axis");
            }
        }
        public string F(string key, params object[] pairs)
        {
            return Regex.Replace(T(key), @"\{(?<key>\w+)(?::(?<format>[^}]+))?\}", match => {
                for (int i = 0; i < pairs.Length; i += 2)
                {
                    if ((string)pairs[i] != match.Groups["key"].Value) continue;
                    var value = pairs[i + 1] as IFormattable;
                    return value == null ? Convert.ToString(pairs[i + 1], CultureInfo.CurrentCulture) : value.ToString(match.Groups["format"].Success ? match.Groups["format"].Value : null, CultureInfo.CurrentCulture);
                }
                throw new FormatException(match.Value);
            });
        }
        public string Error(Exception error)
        {
            var own = error as AcquisitionException;
            return own == null ? F("external_error", "error", error.GetBaseException().Message) : own.InnerException == null ? T(own.Code) : F(own.Code, "error", own.InnerException.Message);
        }
    }
}
