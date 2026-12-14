using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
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
        public const decimal ThresholdLimit = 1000000;
        public readonly int Baud, SyncSeconds, MaxRoundTripMs, WindowSeconds, RefreshMs;
        public void SaveThresholds(decimal max, decimal maxmax)
        {
            if (max < 0 || max > ThresholdLimit || maxmax < 0 || maxmax > ThresholdLimit)
                throw new AcquisitionException("settings_invalid");
            string path = Path.Combine(Root, "INI", "Accelerometer.ini");
            var lines = new List<string>(File.ReadAllLines(path));
            int start = lines.FindIndex(line => line.Trim().Equals("[ui]", StringComparison.OrdinalIgnoreCase));
            if (start < 0) throw new AcquisitionException("settings_invalid");
            int end = start + 1;
            while (end < lines.Count && !lines[end].TrimStart().StartsWith("[")) end++;
            string[] keys = { "max", "maxmax" }; decimal[] values = { max, maxmax };
            for (int k = 0; k < keys.Length; k++) {
                int at = lines.FindIndex(start + 1, end - start - 1, line => Regex.IsMatch(line, @"^\s*" + keys[k] + @"\s*=", RegexOptions.IgnoreCase));
                string entry = keys[k] + " = " + values[k].ToString(CultureInfo.InvariantCulture);
                if (at >= 0) lines[at] = entry;
                else { lines.Insert(end, entry); end++; }
            }
            File.WriteAllLines(path, lines);
            Max = max; MaxMax = maxmax;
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
            var ini = new Ini(Path.Combine(Root, "INI", "Accelerometer.ini"));
            Baud = ini.Int("serial", "baud"); Port = ini.Get("serial", "port");
            SyncSeconds = ini.Int("clock", "sync_interval_s"); MaxRoundTripMs = ini.Int("clock", "max_round_trip_ms");
            Cli = ini.Get("firmware", "arduino_cli"); Fqbn = ini.Get("firmware", "fqbn");
            WindowSeconds = ini.Int("ui", "window_s"); RefreshMs = ini.Int("ui", "refresh_ms");
            decimal max, maxmax;
            if (!decimal.TryParse(ini.Has("ui", "max") ? ini.Get("ui", "max") : "10", NumberStyles.Float, CultureInfo.InvariantCulture, out max) ||
                !decimal.TryParse(ini.Has("ui", "maxmax") ? ini.Get("ui", "maxmax") : "20", NumberStyles.Float, CultureInfo.InvariantCulture, out maxmax) ||
                max < 0 || max > ThresholdLimit || maxmax < 0 || maxmax > ThresholdLimit)
                throw new AcquisitionException("settings_invalid");
            Max = max; MaxMax = maxmax;
            if (Baud < 115200 || Baud > 2000000 || SyncSeconds < 5 || SyncSeconds > 300 || MaxRoundTripMs < 1 || MaxRoundTripMs > 1000 || WindowSeconds < 1 || WindowSeconds > 60 || RefreshMs < 50 || RefreshMs > 1000)
                throw new AcquisitionException("settings_invalid");
        }
    }
    public sealed class Language
    {
        readonly Ini ini;
        public Language(string root) { ini = new Ini(Path.Combine(root, "INI", "Language.ini")); }
        public string T(string key) { return ini.Get("Accelerometer", key); }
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
