using System;
using System.IO;
using System.Linq;
using SimHub2SimRig.Com;
using SimHub2SimRig.Shared;

namespace SimHub2SimRig.Tests
{
    public static partial class TestProgram
    {
        static void ComConfigurationFirstRun()
        {
            string directory = Prepare(root);
            var files = new[] { Configuration.ModbusFileName, Configuration.RigFileName, Configuration.A6FileName, Configuration.FileName };
            foreach (string file in files) File.Delete(Path.Combine(directory, "INI", file));
            string child = Path.Combine(directory, "bin", "nested"); Directory.CreateDirectory(child);
            Equal(directory, (string)typeof(Configuration).GetMethod("FindRootFrom", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).Invoke(null, new object[] { child, Configuration.FileName }), "COM discovers its root using only the General template");
            new Configuration(directory);
            foreach (string file in files)
            {
                string path = Path.Combine(directory, "INI", file);
                string template = Path.Combine(directory, "INI", "Templates", ComConfigurationFiles.TemplateFileName(file));
                Check(File.ReadAllBytes(template).SequenceEqual(File.ReadAllBytes(path)), "COM creates a complete local copy of " + file);
                File.AppendAllText(path, "\n; local settings must survive\n");
                byte[] existing = File.ReadAllBytes(path);
                File.WriteAllText(template, "invalid template");
                var attributes = File.GetAttributes(path);
                try
                {
                    File.SetAttributes(path, attributes | FileAttributes.ReadOnly);
                    new Configuration(directory);
                    Check(existing.SequenceEqual(File.ReadAllBytes(path)), "Existing local settings survive changed templates");
                    Check((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0, "Existing file attributes remain unchanged");
                }
                finally { File.SetAttributes(path, attributes); }
                File.Delete(template);
                new Configuration(directory);
                Check(existing.SequenceEqual(File.ReadAllBytes(path)), "An existing local file needs no template");
                File.Delete(path);
                Throws<FileNotFoundException>(() => new Configuration(directory), "Missing file and template report a file error");
                File.WriteAllText(template, "invalid template");
                Throws<InvalidDataException>(() => new Configuration(directory), "Malformed template is rejected before publication");
                Check(!File.Exists(path) && Directory.GetFiles(Path.Combine(directory, "INI"), "*.tmp").Length == 0, "Failed template creation leaves no incomplete files");
                File.Copy(Path.Combine(root, "INI", "Templates", ComConfigurationFiles.TemplateFileName(file)), template, true);
                File.SetAttributes(template, File.GetAttributes(template) | FileAttributes.ReadOnly);
                new Configuration(directory);
                Check((File.GetAttributes(path) & FileAttributes.ReadOnly) == 0, "A read-only template produces a writable local file");
            }
            foreach (string file in files) File.Delete(Path.Combine(directory, "INI", file));
            System.Threading.Tasks.Parallel.For(0, 8, _ => new Configuration(directory));
            foreach (string file in files)
                Check(File.ReadAllBytes(Path.Combine(directory, "INI", file)).SequenceEqual(File.ReadAllBytes(Path.Combine(directory, "INI", "Templates", ComConfigurationFiles.TemplateFileName(file)))), "Concurrent starts publish a complete file: " + file);
            Equal(0, Directory.GetFiles(Path.Combine(directory, "INI"), "*.tmp").Length, "Concurrent starts leave no temporary files");
            DisplayConfigurationFirstRun();
        }
        static void DisplayConfigurationFirstRun()
        {
            string directory = Prepare(root);
            foreach (string file in new[] { HmiConfiguration.FileName, "Accelerometer.ini" })
            {
                string path = Path.Combine(directory, "INI", file);
                string template = Path.Combine(directory, "INI", "Templates", IniConfigurationFiles.TemplateFileName(file));
                Action load = () => { if (file == HmiConfiguration.FileName) new HmiConfiguration(directory); else IniConfigurationFiles.EnsureLocal(directory, file); };
                File.Delete(path);
                string child = Path.Combine(directory, "bin", "nested"); Directory.CreateDirectory(child);
                Equal(directory, (string)typeof(Configuration).GetMethod("FindRootFrom", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).Invoke(null, new object[] { child, file }), "Root discovery works with only the template: " + file);
                System.Threading.Tasks.Parallel.For(0, 8, _ => load());
                Check(File.ReadAllBytes(template).SequenceEqual(File.ReadAllBytes(path)), "Concurrent first starts copy the display template: " + file);
                File.AppendAllText(path, "\n; preserve local display settings\n");
                byte[] existing = File.ReadAllBytes(path), defaults = File.ReadAllBytes(template);
                File.Delete(template); load();
                Check(existing.SequenceEqual(File.ReadAllBytes(path)), "Existing display configuration works without a template: " + file);
                File.Delete(path);
                Throws<FileNotFoundException>(() => load(), "Missing display template is reported: " + file);
                File.WriteAllText(template, "invalid template");
                Throws<InvalidDataException>(() => load(), "Invalid display template is rejected: " + file);
                Check(!File.Exists(path), "Invalid display template leaves no local file: " + file);
                File.WriteAllBytes(template, defaults);
                File.SetAttributes(template, FileAttributes.ReadOnly);
                load();
                Check((File.GetAttributes(path) & FileAttributes.ReadOnly) == 0, "Display settings copied from read-only templates are writable: " + file);
                File.SetAttributes(template, FileAttributes.Normal);
            }
            Equal(0, Directory.GetFiles(Path.Combine(directory, "INI"), "*.tmp").Length, "Display first starts leave no temporary files");
        }
        static void SplitComConfiguration()
        {
            string directory = Prepare(root);
            var modbusPath = Path.Combine(directory, "INI", Configuration.ModbusFileName);
            var rigPath = Path.Combine(directory, "INI", Configuration.RigFileName);
            var generalPath = Path.Combine(directory, "INI", Configuration.FileName);
            var a6Path = Path.Combine(directory, "INI", Configuration.A6FileName);
            Check(new Ini(modbusPath).Sections.SequenceEqual(new[] { "modbus", "modbus_connection_1", "modbus_connection_2", "modbus_connection_3" }), "Modbus file owns only bus settings");
            Check(new Ini(rigPath).Sections.SequenceEqual(new[] { "rig", "axis_1", "axis_2", "axis_3", "axis_4_7" }), "Rig file owns geometry and axis settings");
            Check(new Ini(a6Path).Sections.SequenceEqual(new[] { "a6_init" }), "A6 file owns only drive initialization settings");
            Check(!new Ini(generalPath).Has("a6_init"), "General file contains no drive initialization section");
            File.WriteAllText(modbusPath, File.ReadAllText(modbusPath).Replace("baud = 115200", "baud = 57600"));
            File.WriteAllText(rigPath, File.ReadAllText(rigPath).Replace("speed_mm_s = 200.0", "speed_mm_s = 180.0"));
            File.WriteAllText(generalPath, File.ReadAllText(generalPath)
                .Replace("axis_status_refresh_ms = 1000", "axis_status_refresh_ms = 1500")
                .Replace("reference_spindle_pitch_mm = 10.0", "reference_spindle_pitch_mm = 20.0")
                .Replace("reference_app_units_per_mm = 1000", "reference_app_units_per_mm = 250")
                .Replace("homing_wait_timeout_s = 60.0", "homing_wait_timeout_s = 75.0"));
            File.WriteAllText(a6Path, File.ReadAllText(a6Path).Replace("c10_04 = 100", "c10_04 = 1234"));
            var config = new Configuration(directory);
            Equal(57600, config.Ini.Int("modbus", "baud"), "Modbus changes are loaded from their file");
            Near(180, config.Axes[6].Speed, "Renamed grouped rig section supplies axes 4 through 7");
            Equal(1500, config.Ini.Int("control", "axis_status_refresh_ms"), "General changes are loaded from their file");
            Near(20, config.Ini.Number("control", "reference_spindle_pitch_mm"), "Reference spindle pitch is loaded from General control settings");
            Equal(250, config.Ini.Int("control", "reference_app_units_per_mm"), "Reference app units are loaded from General control settings");
            Near(500, config.UnitsPerMm(1), "Unit conversion reads reference values from control");
            Equal(4, config.Ini.Int("rig", "hub_axis_from"), "Hub axis range is loaded from Rig settings");
            Equal(7, config.Ini.Int("rig", "hub_axis_to"), "Hub axis range is loaded from Rig settings");
            Check(!config.Ini.Has("control", "hub_axis_from") && !config.Ini.Has("control", "hub_axis_to"), "Hub axis range is absent from Control settings");
            Near(75, config.Ini.Number("HOMING", "homing_wait_timeout_s"), "Homing timeout is loaded from HOMING settings");
            Check(!config.Ini.Has("motion_limits"), "The empty motion_limits section is removed");
            Equal(1234, config.Ini.Int("a6_init", "c10_04"), "A6 changes are loaded from their file");
            foreach (string file in new[] { modbusPath, rigPath, a6Path, generalPath })
            {
                string contents = File.ReadAllText(file);
                string templatePath = Path.Combine(directory, "INI", "Templates", ComConfigurationFiles.TemplateFileName(Path.GetFileName(file)));
                string templateContents = File.ReadAllText(templatePath);
                File.Delete(file);
                File.Delete(templatePath);
                try { Throws<FileNotFoundException>(() => new Configuration(directory), "A missing Com file requires its template"); }
                finally { File.WriteAllText(file, contents); File.WriteAllText(templatePath, templateContents); }
            }
            File.AppendAllText(generalPath, "\n[modbus]\nbaud = 9600\n");
            Throws<InvalidDataException>(() => new Configuration(directory), "Sections in different files cannot silently override each other");
        }
        static void MonitorPlacement()
        {
            string directory = Prepare(root), path = Path.Combine(directory, "INI", HmiConfiguration.FileName);
            string original = File.ReadAllText(path);
            foreach (int number in new[] { 1, 2, 999 })
            {
                File.WriteAllText(path, original.Replace("monitor = 2", "monitor = " + number));
                var ui = new SimHub2SimRig.HMI.UiContext(directory);
                var expected = System.Windows.Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == @"\\.\DISPLAY" + number) ?? System.Windows.Forms.Screen.PrimaryScreen;
                using (var form = new SimHub2SimRig.HMI.MainForm(ui))
                {
                    Equal(System.Windows.Forms.FormStartPosition.Manual, form.StartPosition, "HMI uses the configured startup position");
                    Equal(expected.WorkingArea.Left + 25, form.Left, "Selected monitor horizontal position, monitor=" + number);
                    Equal(expected.WorkingArea.Top + 25, form.Top, "Selected monitor vertical position, monitor=" + number);
                }
            }
            File.WriteAllText(path, original.Replace("monitor = 2", "monitor = 0"));
            Throws<InvalidDataException>(() => new HmiConfiguration(directory), "Monitor numbers start at one");
            File.WriteAllText(path, original.Replace("monitor = 2", ""));
            Equal(2, new HmiConfiguration(directory).Monitor, "Existing HMI INIs default to monitor two");
        }
        static void ConfigurationSeparation()
        {
            string comRoot = Prepare(root), hmiRoot = Prepare(root);
            File.Delete(Path.Combine(comRoot, "INI", HmiConfiguration.FileName));
            File.Delete(Path.Combine(comRoot, "INI", "Templates", IniConfigurationFiles.TemplateFileName(HmiConfiguration.FileName)));
            string comPath = Path.Combine(comRoot, "INI", Configuration.FileName);
            string comText = File.ReadAllText(comPath).Replace("position_min = 0", "position_min = 100").Replace("position_max = 131071", "position_max = 120000")
                .Replace("warning_after_operating_hours = 80.0", "warning_after_operating_hours = 77.0").Replace("alarm_after_operating_hours = 100.0", "alarm_after_operating_hours = 99.0");
            File.WriteAllText(comPath, comText);
            var com = new Configuration(comRoot);
            Equal(120000, com.RawMax, "Motion scaling uses simhub.position_max");
            Check(!com.Ini.Has("motion_limits", "raw_position_max"), "The obsolete motion range key is absent");
            Check(!com.Ini.Has("ui"), "Com configuration has no display settings");
            Equal(1000, com.Ini.Int("control", "axis_status_refresh_ms"), "Axis-status polling belongs to Com");
            Throws<FileNotFoundException>(() => new HmiConfiguration(comRoot), "HMI requires its own INI");
            Status settings;
            using (var engine = new Engine(com, true))
            {
                settings = Json.Decode<Status>(Json.Encode(engine.Snapshot()));
                var axis = com.Axes[0];
                Near(axis.Minimum + axis.Zero, engine.TargetMm(1, 0), "Zero remains the lower motion endpoint");
                Near((axis.Minimum + axis.Maximum) / 2 + axis.Zero, engine.TargetMm(1, 60000), "SimHub range midpoint maps to the motion center");
                Near(axis.Maximum + axis.Zero, engine.TargetMm(1, 120000), "SimHub maximum maps to the upper motion endpoint");
            }
            Equal(100, settings.SimHubPositionMin, "IPC exports the configured input minimum");
            Equal(120000, settings.SimHubPositionMax, "IPC exports the configured input maximum");
            Equal(com.RawMax, settings.RawPositionMax, "IPC exports the maintenance position range");
            Near(77, settings.GreaseWarningHours, "IPC exports the configured grease warning");
            Near(99, settings.GreaseAlarmHours, "IPC exports the configured grease alarm");

            File.Delete(Path.Combine(hmiRoot, "INI", Configuration.FileName));
            File.Delete(Path.Combine(hmiRoot, "INI", "Templates", ComConfigurationFiles.TemplateFileName(Configuration.FileName)));
            var hmi = new HmiConfiguration(hmiRoot);
            Check(hmi.Ini.Sections.SequenceEqual(new[] { "ui" }), "HMI configuration contains only its own display settings");
            Equal(100, hmi.Ini.Int("ui", "refresh_ms"), "HMI retains the configured refresh interval");
            Throws<FileNotFoundException>(() => new Configuration(hmiRoot), "Com requires its own INI");
            var ui = new SimHub2SimRig.HMI.UiContext(hmiRoot, "SimHub2SimRig.ConfigTests." + Guid.NewGuid().ToString("N"));
            using (var form = new SimHub2SimRig.HMI.MainForm(ui))
            {
                settings.Grease["1"].playtimeMinutes = 78 * 60;
                form.UpdateStatus(settings);
                var rig = Descendants(form).OfType<SimHub2SimRig.HMI.RigView>().Single();
                Equal(100, rig.RawMin, "HMI uses the range received from Com");
                Equal(120000, rig.RawMax, "HMI does not load range settings from disk");
                var grid = Descendants(form).OfType<System.Windows.Forms.DataGridView>().Single(g => !(g is SimHub2SimRig.HMI.LogTable));
                Equal(ui.T("MainDialog", "grease_soon_required"), Convert.ToString(grid.Rows[0].Cells[4].Value), "HMI uses Com's grease thresholds");
            }
            string hmiPath = Path.Combine(hmiRoot, "INI", HmiConfiguration.FileName);
            File.WriteAllText(hmiPath, File.ReadAllText(hmiPath).Replace("refresh_ms = 100", "refresh_ms = 0"));
            Throws<InvalidDataException>(() => new HmiConfiguration(hmiRoot), "HMI validates its own refresh interval");
            File.WriteAllText(Path.Combine(comRoot, "INI", HmiConfiguration.FileName), "invalid HMI config");
            Equal(7, new Configuration(comRoot).Axes.Length, "A malformed HMI INI does not prevent Com startup");
            File.WriteAllText(Path.Combine(hmiRoot, "INI", Configuration.FileName), "invalid Com config");
            File.Copy(Path.Combine(root, "INI", "Templates", IniConfigurationFiles.TemplateFileName(HmiConfiguration.FileName)), hmiPath, true);
            Equal(100, new HmiConfiguration(hmiRoot).Ini.Int("ui", "refresh_ms"), "A malformed Com INI does not prevent HMI startup");
        }
    }
}
