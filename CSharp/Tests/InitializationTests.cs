using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SimHub2SimRig.Com;
using SimHub2SimRig.Shared;

namespace SimHub2SimRig.Tests
{
    public static partial class TestProgram
    {
        static string SetIniSectionValue(string text, string section, string key, string value)
        {
            var match = System.Text.RegularExpressions.Regex.Match(text, @"(?ms)^\[" + System.Text.RegularExpressions.Regex.Escape(section) + @"\]\r?\n.*?(?=^\[|\z)");
            if (!match.Success) throw new InvalidDataException("Missing INI section: " + section);
            string updated = System.Text.RegularExpressions.Regex.Replace(match.Value, @"(?m)^" + System.Text.RegularExpressions.Regex.Escape(key) + @"\s*=.*$", key + " = " + value);
            if (updated == match.Value) throw new InvalidDataException("Missing INI key: " + section + "." + key);
            return text.Substring(0, match.Index) + updated + text.Substring(match.Index + match.Length);
        }
        static string[] WithAdditionalInitParameters(string[] reference)
        {
            // The Python reference predates the conditional JSON initialization.
            // Adapt INIT's status capture and conditional parameter writes.
            var expected = new List<string>();
            var wordOrderRead = new HashSet<int>();
            for (int index = 0; index < reference.Length; index++)
            {
                string frame = reference[index];
                int axis = int.Parse(frame.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                if (frame.Substring(2, 6) == "030A06") wordOrderRead.Add(axis);
                if (frame.Substring(2, 10) == "0604110000" && index + 1 < reference.Length && reference[index + 1].Substring(2, 10) == "0304010001")
                {
                    int end = Array.FindIndex(reference, index, value => value.Substring(2, 6) == "060A05");
                    expected.Add(Hex(Rtu.Read(axis, 0x0401)));
                    if (reference[end].Substring(8, 4) == "0000")
                    {
                        expected.Add(frame); expected.Add(reference[index + 1]);
                        expected.Add(Hex(Rtu.Write(axis, 0x0022, 1))); expected.Add(reference[end]);
                        index = end; continue;
                    }
                }
                // Word order is now cached per drive instead of globally.
                if (frame.Substring(2, 2) == "10" && axis != 0 && wordOrderRead.Add(axis)) expected.Add(Hex(Rtu.Read(axis, 0x0a06)));
                expected.Add(frame);
            }
            return expected.ToArray();
        }
        static void InitializationSettings()
        {
            string directory = Prepare(root), path = Path.Combine(directory, "INI", Configuration.A6FileName);
            string rigPath = Path.Combine(directory, "INI", Configuration.RigFileName);
            string rig = File.ReadAllText(rigPath);
            foreach (var setting in new[] {
                new[] { "axis_1", "minimum_mm", "-80" }, new[] { "axis_1", "maximum_mm", "120" }, new[] { "axis_1", "homing_mm", "-70" },
                new[] { "axis_4_7", "minimum_mm", "-60" }, new[] { "axis_4_7", "maximum_mm", "90" }, new[] { "axis_4_7", "homing_mm", "-50" }
            }) rig = SetIniSectionValue(rig, setting[0], setting[1], setting[2]);
            File.WriteAllText(rigPath, rig);
            string original = File.ReadAllText(path);
            var values = new Dictionary<string, int> {
                { "c00_22", 0 }, { "c03_02", 123456 }, { "c03_04", 654321 },
                { "c04_01", 0 }, { "c04_05", 0 }, { "c04_08", 5 }, { "c04_12", 123 },
                { "c04_14", 20 }, { "c04_18", 24 }, { "c04_1c", 4 },
                { "c05_0a", 45678 }, { "c05_0c", 987 }, { "c10_00", 1 },
                { "c10_01", -1 }, { "c10_04", 12345 }, { "c10_06", 54321 }
            };
            string text = original;
            foreach (var pair in values)
                text = System.Text.RegularExpressions.Regex.Replace(text, @"(?m)^" + pair.Key + @" = [^\r\n]+", pair.Key + " = " + pair.Value.ToString(CultureInfo.InvariantCulture));
            text = text.Replace("c01_13_axes_4_7 = 1", "c01_13_axes_4_7 = 2").Replace("c01_14_axes_4_7 = 100", "c01_14_axes_4_7 = 250")
                .Replace("parameter_delay_ms = 200", "parameter_delay_ms = 30").Replace("save_delay_ms = 200", "save_delay_ms = 40").Replace("restart_delay_ms = 2000", "restart_delay_ms = 50");
            File.WriteAllText(path, text);
            var settings = new Configuration(directory);
            using (var engine = new Engine(settings, true))
                foreach (int axisId in new[] { 1, 4 })
                {
                    var axis = settings.Axes[axisId - 1];
                    Near(axis.Minimum + axis.Zero, engine.TargetMm(axisId, 0), "Per-axis lower limit maps to raw minimum");
                    Near(axis.Maximum + axis.Zero, engine.TargetMm(axisId, settings.RawMax), "Per-axis upper limit maps to raw maximum");
                    double offset = 2.5;
                    Equal(0, Playback.RawFromTarget(settings, axisId, axis.Minimum + offset, offset), "Playback maps the per-axis lower limit back to raw minimum");
                    Equal(settings.RawMax, Playback.RawFromTarget(settings, axisId, axis.Maximum + offset, offset), "Playback maps the per-axis upper limit back to raw maximum");
                }
            foreach (int axis in settings.Enabled())
            foreach (bool save in new[] { false, true })
                foreach (bool high in new[] { false, true })
                    using (var bus = new Modbus(settings))
                    {
                        bus.Connect(b => {
                            var wire = new VirtualWire(b.Axes, high);
                            foreach (int a in b.Axes)
                            {
                                wire.Set(a, 0x0401, save ? 1 : 0);
                                wire.Set(a, 0x0006, a <= 3 ? 700 : 180);
                                wire.Set(a, 0x0113, 3); wire.Set(a, 0x0114, 321);
                            }
                            return wire;
                        });
                        var delays = new List<double>();
                        var motion = new MotionController(settings, bus, delays.Add);
                        motion.Initialize(axis);
                        Equal(axis <= 3 ? 700 : 180, bus.Read(axis, 0x0006)[0], "INIT preserves the existing C00.06 register for axis " + axis);
                        Equal(3, bus.Read(axis, 0x0113)[0], "INIT preserves C01.13 without a differing JSON value, axis " + axis);
                        Equal(321, bus.Read(axis, 0x0114)[0], "INIT preserves C01.14 without a differing JSON value, axis " + axis);
                        foreach (var pair in values)
                        {
                            int address = int.Parse(pair.Key.Substring(1).Replace("_", ""), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                            bool wide = new[] { 0x0302, 0x0304, 0x050a, 0x1004, 0x1006 }.Contains(address);
                            long actual = wide ? bus.ReadU32(axis, address) : bus.Read(axis, address)[0];
                            Equal(!save ? 0L : wide ? (long)pair.Value : pair.Value & 65535L, actual, "Configured INIT register " + pair.Key);
                        }
                        Equal(save ? 1 : 0, bus.Read(axis, 0x0a05)[0], "Saving compares the configured C04.01 target with the old register value");
                        Check(delays.SequenceEqual(save ? new[] { .03, .04, .05 } : new[] { .03 }), "Configured INIT delays and conditional save waits");
                        Equal(0, bus.Read(axis, 0x0411)[0], "INIT keeps servo off");
                        Equal(save ? (long)settings.Units(axis, settings.Axes[axis - 1].Maximum) : 0, bus.ReadU32(axis, 0x0e00, true), "Upper limit still uses axis conversion");
                        Equal(save ? (long)settings.Units(axis, settings.Axes[axis - 1].Minimum) : 0, bus.ReadU32(axis, 0x0e03, true), "Lower limit still uses signed axis conversion");
                        Equal(save ? (long)settings.Units(axis, settings.Axes[axis - 1].Homing) : 0, bus.ReadU32(axis, 0x100b, true), "Homing offset still uses axis conversion");
                        motion.StartHoming(axis, true, true, false);
                        Equal(1, bus.Read(axis, 0x1000)[0], "Homing preserves configured trigger mode");
                        Equal((long)settings.Ini.Int("HOMING", "homing_accel_ms"), bus.ReadU32(axis, 0x1004), "Active homing uses its dedicated acceleration");
                        Equal((long)settings.Ini.Int("HOMING", "homing_decel_ms"), bus.ReadU32(axis, 0x1006), "Active homing uses its dedicated deceleration");
                        Equal((long)settings.Units(axis, settings.Axes[axis - 1].Homing), bus.ReadU32(axis, 0x100b, true), "Active homing uses the axis-specific offset");
                    }
            foreach (var invalid in new[] {
                new[] { "c01_13_axes_4_7 = 1", "c01_13_axes_4_7 = -1" },
                new[] { "c01_13_axes_4_7 = 1", "c01_13_axes_4_7 = 5" },
                new[] { "c01_14_axes_4_7 = 100", "c01_14_axes_4_7 = -1" },
                new[] { "c01_14_axes_4_7 = 100", "c01_14_axes_4_7 = 2001" },
                new[] { "c03_02 = 131072", "c03_02 = 0" },
                new[] { "c04_01 = 1", "c04_01 = 2" },
                new[] { "c04_12 = 1", "c04_12 = 65536" },
                new[] { "c05_0c = 10", "c05_0c = 4" },
                new[] { "c10_01 = 17", "c10_01 = -3" },
                new[] { "c10_04 = 100", "c10_04 = 3600001" },
                new[] { "save_delay_ms = 200", "save_delay_ms = -100" },
                new[] { "save_delay_ms = 200", "save_delay_ms = NaN" }
            })
            {
                File.WriteAllText(path, original.Replace(invalid[0], invalid[1]));
                Throws<InvalidDataException>(() => new Configuration(directory), "Reject invalid INIT setting before connecting: " + invalid[1]);
            }
        }

        static void InitializationPhases()
        {
            var settings = new Configuration(Prepare(root));
            foreach (bool high in new[] { false, true })
            using (var bus = new Modbus(settings))
            {
                VirtualWire selected = null;
                bus.Connect(b => {
                    var wire = new VirtualWire(b.Axes, high);
                    if (b.Axes.Contains(1)) selected = wire;
                    return wire;
                });
                var delays = new List<double>();
                var motion = new MotionController(settings, bus, delays.Add);
                int initialStatus = motion.PrepareParameters(1);
                Equal(1, initialStatus, "PrepareParameters preserves the initial status");
                Check(selected.Frames.Select(Hex).SequenceEqual(new[] { Hex(Rtu.Read(1, 0x0401)), Hex(Rtu.Write(1, 0x0411, 0)) }), "PrepareParameters reads status and switches the servo off");
                Equal(0, delays.Count, "Prepare adds no parameter or save delay");
                motion.SetParameters(1, new[] {
                    new MotionController.ParameterValue(0x0114, 123),
                    new MotionController.ParameterValue(0x0302, uint.MaxValue, true),
                    new MotionController.ParameterValue(0x100b, -1234567, true),
                    new MotionController.ParameterValue(0x1001, -1),
                    new MotionController.ParameterValue(0x1006, 0, true)
                });
                Equal(123, bus.Read(1, 0x0114)[0], "SetParameters accepts a custom 16-bit value");
                Equal((long)uint.MaxValue, bus.ReadU32(1, 0x0302), "SetParameters preserves unsigned 32-bit values and word order");
                Equal(-1234567L, bus.ReadU32(1, 0x100b, true), "SetParameters preserves signed 32-bit values and word order");
                Equal(-1, bus.ReadI16(1, 0x1001), "SetParameters preserves signed 16-bit values");
                Check(selected.Frames.Any(frame => frame[1] == 16 && (frame[2] << 8 | frame[3]) == 0x1006 && frame[5] == 2), "Zero still uses a two-register write for a 32-bit parameter");
                Equal(1, bus.Read(1, 0x0401)[0], "SetParameters does not write parameters absent from the list");
                Check(!selected.Frames.Any(frame => frame[1] == 6 && (frame[2] << 8 | frame[3]) == 0x0a05), "SetParameters does not finalize or save");
                Check(delays.SequenceEqual(new[] { settings.Ini.Number("a6_init", "parameter_delay_ms") / 1000.0 }), "SetParameters applies the configured parameter delay once");
                int before = selected.Frames.Count;
                Throws<ArgumentNullException>(() => motion.SetParameters(1, new[] { new MotionController.ParameterValue(0x0114, 999), null }), "Invalid parameter list is rejected before writes");
                Equal(before, selected.Frames.Count, "Invalid list produces no partial drive writes");
                motion.FinalizeParameters(1, false, initialStatus, true);
                Equal(0, bus.Read(1, 0x0a05)[0], "Finalize can finish without saving");
                motion.FinalizeParameters(1, true, initialStatus, true);
                Equal(1, bus.Read(1, 0x0a05)[0], "Finalize can save parameters");
                Check(delays.SequenceEqual(new[] { settings.Ini.Number("a6_init", "parameter_delay_ms") / 1000.0, settings.Ini.Number("a6_init", "save_delay_ms") / 1000.0, settings.Ini.Number("a6_init", "restart_delay_ms") / 1000.0 }), "Finalize preserves conditional save and restart delays");
            }
        }
    }
}
