using System;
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
        public readonly int Baud, SyncSeconds, MaxRoundTripMs, WindowSeconds, RefreshMs;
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
