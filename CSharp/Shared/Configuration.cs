using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace SimHub2SimRig.Shared
{
    public sealed class Ini
    {
        readonly Dictionary<string, Dictionary<string, string>> data = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        public Ini(params string[] paths)
        {
            foreach (string path in paths) Read(path);
        }
        void Read(string path)
        {
            string section = "";
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#")) continue;
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    section = line.Substring(1, line.Length - 2);
                    if (data.ContainsKey(section)) throw new InvalidDataException("Duplicate INI section: " + section);
                    data[section] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                }
                else
                {
                    int at = line.IndexOf('=');
                    if (at < 0 || !data.ContainsKey(section)) throw new InvalidDataException("Invalid INI line: " + raw);
                    string key = line.Substring(0, at).Trim();
                    if (data[section].ContainsKey(key)) throw new InvalidDataException("Duplicate INI key: " + key);
                    data[section][key] = line.Substring(at + 1).Trim();
                }
            }
        }
        public IEnumerable<string> Sections { get { return data.Keys; } }
        public IEnumerable<string> Keys(string section) { return data[section].Keys; }
        public bool Has(string section) { return data.ContainsKey(section); }
        public bool Has(string section, string key) { return data.ContainsKey(section) && data[section].ContainsKey(key); }
        public string Get(string section, string key) { return data[section][key].Replace("\\n", "\n"); }
        public double Number(string section, string key)
        {
            double value = double.Parse(Get(section, key), CultureInfo.InvariantCulture);
            if (double.IsNaN(value) || double.IsInfinity(value)) throw new InvalidDataException(section + "." + key + " must be finite");
            return value;
        }
        public int Int(string section, string key) { return int.Parse(Get(section, key), CultureInfo.InvariantCulture); }
        public bool Bool(string section, string key)
        {
            string value = Get(section, key).ToLowerInvariant();
            if (new[] { "1", "yes", "true", "on" }.Contains(value)) return true;
            if (new[] { "0", "no", "false", "off" }.Contains(value)) return false;
            throw new InvalidDataException("Invalid boolean: " + value);
        }
        public int[] Ints(string section, string key) { return Get(section, key).Split(',').Where(s => s.Trim().Length > 0).Select(s => int.Parse(s.Trim(), CultureInfo.InvariantCulture)).ToArray(); }
    }
    public sealed class AxisConfig
    {
        public int Id;
        public bool Enabled;
        public double Pitch, Minimum, Maximum, Homing, Zero, Speed;
        public int Accel, Decel;
    }
    public sealed class BusConfig { public string Port; public int[] Axes; }
    public static class IniConfigurationFiles
    {
        public static string TemplateFileName(string localFileName)
        { return Path.GetFileNameWithoutExtension(localFileName) + ".template.ini"; }
        public static void EnsureLocal(string root, params string[] files)
        {
            foreach (string file in files)
            {
                string path = Path.Combine(root, "INI", file);
                if (File.Exists(path)) continue;
                string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.Copy(Path.Combine(root, "INI", "Templates", TemplateFileName(file)), temporary);
                    File.SetAttributes(temporary, File.GetAttributes(temporary) & ~FileAttributes.ReadOnly);
                    new Ini(temporary);
                    // Publish a complete copy; a concurrent start may win.
                    try { File.Move(temporary, path); }
                    catch (IOException) { if (!File.Exists(path)) throw; }
                }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }
        }
    }
    public static class ComConfigurationFiles
    {
        public static string TemplateFileName(string localFileName)
        { return IniConfigurationFiles.TemplateFileName(localFileName); }
        public static void EnsureLocal(string root)
        { IniConfigurationFiles.EnsureLocal(root, Configuration.ModbusFileName, Configuration.RigFileName, Configuration.A6FileName, Configuration.FileName); }
    }
    public sealed class Configuration
    {
        public const string FileName = "SimHub2SimRigCom_General.ini";
        public const string ModbusFileName = "SimHub2SimRigCom_MODBUS.ini";
        public const string RigFileName = "SimHub2SimRigCom_RIG.ini";
        public const string A6FileName = "SimHub2SimRigCom_A6.ini";
        public readonly string Root;
        public readonly Ini Ini;
        public readonly AxisConfig[] Axes;
        public readonly BusConfig[] Buses;
        public readonly int RawMax;
        public readonly double PortOpenRetryDelaySeconds;
        public Configuration(string root)
        {
            Root = Path.GetFullPath(root);
            ComConfigurationFiles.EnsureLocal(Root);
            Ini = new Ini(Path.Combine(Root, "INI", ModbusFileName), Path.Combine(Root, "INI", RigFileName), Path.Combine(Root, "INI", A6FileName), Path.Combine(Root, "INI", FileName));
            PortOpenRetryDelaySeconds = Ini.Has("modbus", "port_open_retry_delay_ms") ? Ini.Number("modbus", "port_open_retry_delay_ms") / 1000.0 : 10.0;
            Require(PortOpenRetryDelaySeconds > 0, "Must be positive: modbus:port_open_retry_delay_ms");
            int count = Ini.Int("rig", "maximum_axes");
            if (count != 7) throw new InvalidDataException("Seven axes are required by the recording and geometry contracts");
            Axes = new AxisConfig[count];
            var sections = new Dictionary<int, string>();
            foreach (string section in Ini.Sections.Where(s => s.StartsWith("axes_") || s == "axis_4_7"))
                foreach (int axis in Ini.Ints(section, "axes"))
                {
                    Require(axis >= 1 && axis <= count && !sections.ContainsKey(axis), "Invalid/duplicate grouped axis");
                    sections.Add(axis, section);
                }
            for (int i = 1; i <= count; i++)
            {
                string section = "axis_" + i;
                if (Ini.Has(section)) { Require(!sections.ContainsKey(i), "Individual and grouped axis parameters overlap"); sections[i] = section; }
                Require(sections.ContainsKey(i), "Missing axis " + i);
                section = sections[i];
                var a = new AxisConfig { Id = i, Enabled = Ini.Bool(section, "enabled"), Pitch = Ini.Number(section, "spindle_pitch_mm"), Minimum = Ini.Number(section, "minimum_mm"), Maximum = Ini.Number(section, "maximum_mm"), Homing = Ini.Number(section, "homing_mm"), Zero = Ini.Number(section, "zero_offset_mm"), Speed = Ini.Number(section, "speed_mm_s"), Accel = Ini.Int(section, "accTime"), Decel = Ini.Int(section, "decTime") };
                Require(a.Pitch > 0 && a.Minimum < a.Maximum && a.Speed > 0 && a.Accel >= 100 && a.Decel >= 100, "Invalid axis parameters: " + i);
                Axes[i - 1] = a;
            }
            RawMax = Ini.Int("simhub", "position_max");
            var buses = new List<BusConfig>();
            var ports = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var routed = new HashSet<int>();
            for (int i = 1; i <= Ini.Int("modbus", "connection_count"); i++)
            {
                string section = "modbus_connection_" + i;
                string port = Ini.Get(section, "port");
                int[] axes = Ini.Ints(section, "axes");
                Require(port.Length > 0 && ports.Add(port) && axes.Length > 0, "Invalid/duplicate COM port");
                foreach (int axis in axes) Require(axis >= 1 && axis <= count && routed.Add(axis), "Invalid/duplicate Modbus axis");
                int[] active = axes.Where(a => Axes[a - 1].Enabled).ToArray();
                if (active.Length > 0) buses.Add(new BusConfig { Port = port, Axes = active });
            }
            Require(Axes.Where(a => a.Enabled).All(a => routed.Contains(a.Id)), "Enabled axis missing Modbus route");
            Require(buses.Count > 0, "No enabled Modbus buses");
            Buses = buses.ToArray();
            Require(Ini.Int("simhub", "position_count") == count && RawMax > 0, "Invalid position count/range");
            Require(Ini.Int("simhub", "position_min") < Ini.Int("simhub", "position_max"), "Invalid SimHub range");
            Require(Ini.Int("simhub", "udp_port") >= 1 && Ini.Int("simhub", "udp_port") <= 65535, "Invalid UDP port");
            RequireInitRange("c01_13_axes_4_7", 0, 4);
            RequireInitRange("c01_14_axes_4_7", 0, 2000);
            foreach (string key in new[] { "c00_22", "c04_01", "c04_05" }) RequireInitRange(key, 0, 1);
            foreach (string key in new[] { "c03_02", "c03_04" }) RequireInitRange(key, 1, int.MaxValue);
            foreach (string key in new[] { "c04_08", "c04_14", "c04_18", "c04_1c" }) RequireInitRange(key, 0, 37);
            RequireInitRange("c04_12", 0, 65535);
            RequireInitRange("c05_0c", 5, 3000);
            RequireInitRange("c10_00", 0, 3);
            RequireInitRange("c10_01", -2, 35);
            foreach (string key in new[] { "c05_0a", "c10_04", "c10_06" }) RequireInitRange(key, 0, 3600000);
            foreach (string key in new[] { "parameter_delay_ms", "save_delay_ms", "restart_delay_ms" })
                Require(Ini.Number("a6_init", key) >= 0, "Must be nonnegative: a6_init." + key);
            int hf = Ini.Int("rig", "hub_axis_from"), ht = Ini.Int("rig", "hub_axis_to");
            Require(hf == 4 && ht == 7, "Hub geometry requires axes 4..7");
            foreach (var pair in new[] { "modbus:baud", "modbus:serial_timeout_ms", "modbus:inter_frame_delay_ms", "modbus:response_poll_delay_ms", "modbus:queue_drain_timeout_s", "modbus:task_wait_timeout_s", "modbus:worker_join_timeout_ms", "simhub:sender_cycle_ms", "simhub:disconnect_timeout_ms", "simulation:simulation_interval_ms", "control:actual_position_poll_interval_ms", "control:axis_status_refresh_ms", "control:axis_wait_timeout_s", "control:wait_poll_interval_ms", "control:operation_timeout_s", "control:poll_interval_ms", "control:reference_spindle_pitch_mm", "control:reference_app_units_per_mm", "HOMING:homing_wait_timeout_s", "rig:DistanceFrontDrivesLeft2Right", "rig:DistanceRearDrivesLeft2Right", "rig:DistanceFront2RearDrives", "rig:CenterOfGravityHeight", "leveling:load_rate_units_per_percent", "grease:position_poll_interval_ms", "grease:move_timeout_s" })
            { string[] p = pair.Split(':'); Require(Ini.Number(p[0], p[1]) > 0, "Must be positive: " + pair); }
            Require(Ini.Int("leveling", "load_rate_samples") > 0 && Ini.Int("leveling", "verify_batches") > 0 && Ini.Int("leveling", "settle_checks") > 0, "Invalid leveling sample counts");
            Require(Ini.Ints("leveling", "offset_axes").SequenceEqual(new[] { 4, 5, 6, 7 }), "Leveling requires four hub axes");
            foreach (string name in new[] { "coarse", "medium", "fine" })
            {
                string s = "leveling_stage_" + name;
                Require(Ini.Int(s, "max_iterations") > 0 && Ini.Number(s, "step_mm") > 0, "Invalid leveling stage");
                foreach (string key in new[] { "filter_alpha", "raw_weight" }) Require(Ini.Number(s, key) >= 0 && Ini.Number(s, key) <= 1, "Invalid leveling weight");
            }
            Require(Ini.Number("grease", "warning_after_operating_hours") > 0 && Ini.Number("grease", "warning_after_operating_hours") < Ini.Number("grease", "alarm_after_operating_hours"), "Invalid grease limits");
        }
        void RequireInitRange(string key, int minimum, int maximum)
        {
            int value = Ini.Int("a6_init", key);
            Require(value >= minimum && value <= maximum, "Invalid A6 initialization parameter: a6_init." + key);
        }
        static void Require(bool condition, string message) { if (!condition) throw new InvalidDataException(message); }
        public string PathFor(string relative) { return Path.Combine(Root, relative); }
        public int[] Enabled(int first = 1, int last = 7) { return Axes.Where(a => a.Enabled && a.Id >= first && a.Id <= last).Select(a => a.Id).ToArray(); }
        public double UnitsPerMm(int axis) { return Ini.Number("control", "reference_app_units_per_mm") * Ini.Number("control", "reference_spindle_pitch_mm") / Axes[axis - 1].Pitch; }
        public int Units(int axis, double mm) { return checked((int)Math.Round(mm * UnitsPerMm(axis), MidpointRounding.ToEven)); }
        public int PitchRpm(int axis, int rpm) { return (int)(rpm * Ini.Number("control", "reference_spindle_pitch_mm") / Axes[axis - 1].Pitch); }
        public int SpeedRpm(int axis, double speed) { return (int)(speed * 60.0 / Axes[axis - 1].Pitch); }
        public static string FindRoot(string[] args, string fileName = FileName)
        {
            int at = Array.IndexOf(args, "--root");
            if (at >= 0) { if (at + 1 >= args.Length) throw new ArgumentException("--root needs a directory"); return Path.GetFullPath(args[at + 1]); }
            return FindRootFrom(AppDomain.CurrentDomain.BaseDirectory, fileName);
        }
        internal static string FindRootFrom(string startDirectory, string fileName)
        {
            var dir = new DirectoryInfo(startDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "INI", fileName)) ||
                    File.Exists(Path.Combine(dir.FullName, "INI", "Templates", IniConfigurationFiles.TemplateFileName(fileName)))) return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("INI/" + fileName + " not found; pass --root <directory>");
        }
    }
    public sealed class HmiConfiguration
    {
        public const string FileName = "SimHub2SimRigHMI.ini";
        public readonly string Root;
        public readonly Ini Ini;
        public readonly int Monitor;
        public HmiConfiguration(string root)
        {
            Root = Path.GetFullPath(root);
            IniConfigurationFiles.EnsureLocal(Root, FileName);
            Ini = new Ini(Path.Combine(Root, "INI", FileName));
            Monitor = Ini.Has("ui", "monitor") ? Ini.Int("ui", "monitor") : 2;
            if (Monitor < 1) throw new InvalidDataException("ui.monitor must be at least 1");
            foreach (string key in new[] { "refresh_ms", "trigger_chart_refresh_ms", "trigger_chart_window_s", "trigger_chart_max_ms" })
                if (Ini.Number("ui", key) <= 0) throw new InvalidDataException("Must be positive: ui." + key);
            Ini.Int("ui", "refresh_ms"); Ini.Int("ui", "trigger_chart_refresh_ms");
        }
        public string PathFor(string relative) { return Path.Combine(Root, relative); }
    }
}
