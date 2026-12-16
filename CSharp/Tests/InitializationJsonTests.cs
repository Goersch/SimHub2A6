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
        static void InitializationJsonValues()
        {
            string directory = Prepare(root), path = Path.Combine(directory, "INI/A6.json");
            var document = Json.Read<Dictionary<string, object>>(path);
            var catalogue = (Dictionary<string, object>)document["parameters"];
            Check(!catalogue.Keys.Any(key => key.StartsWith("C0A.", StringComparison.Ordinal)), "C0A is absent from the source catalogue");
            Equal(catalogue.Count, Convert.ToInt32(document["parameterCount"]), "Catalogue count matches after C0A removal");
            Action<string, int, long> actual = (parameter, drive, value) => {
                ((Dictionary<string, object>)((Dictionary<string, object>)catalogue[parameter])["actualValues"])[drive.ToString(CultureInfo.InvariantCulture)] = value;
            };
            var pulseInput = (Dictionary<string, object>)catalogue["C00.22"];
            pulseInput["default"] = 1;
            var readOnlyAddresses = new HashSet<int>(catalogue.Where(pair => Convert.ToBoolean(((Dictionary<string, object>)pair.Value)["readOnly"]))
                .Select(pair => int.Parse(pair.Key.Substring(1, 2) + pair.Key.Substring(4, 2), NumberStyles.HexNumber)));
            Equal(10, readOnlyAddresses.Count, "All ten read-only parameters from the manual are marked");
            foreach (int axis in Enumerable.Range(1, 7))
            {
                actual("C00.22", axis, 1);
                actual("C00.06", axis, 100 + axis);
                actual("C00.02", axis, axis == 7 ? 0 : (long)uint.MaxValue - axis);
                actual("C05.00", axis, -3);
                actual("C06.08", axis, -123456789 - axis);
                actual("C06.0A", axis, 0);
                foreach (var pair in catalogue.Where(pair => Convert.ToBoolean(((Dictionary<string, object>)pair.Value)["readOnly"])))
                    actual(pair.Key, axis, Convert.ToInt64(((Dictionary<string, object>)pair.Value)["default"]) + 1);
                actual("C1B.12", axis, axis <= 3 ? -1310720 : -2621440);
            }
            actual("C00.22", 4, 0);
            Json.Save(path, document);
            string unchanged = File.ReadAllText(path);
            var config = new Configuration(directory);
            foreach (int axis in config.Enabled())
            foreach (bool high in new[] { false, true })
            using (var bus = new Modbus(config))
            {
                var wires = new Dictionary<int, VirtualWire>();
                bus.Connect(b => {
                    var wire = new VirtualWire(b.Axes, high);
                    foreach (int drive in b.Axes)
                    {
                        wires[drive] = wire;
                        wire.Set(drive, 0x0401, config.Ini.Int("a6_init", "c04_01"));
                    }
                    wire.Override = frame => (frame[1] == 6 || frame[1] == 16) && readOnlyAddresses.Contains(frame[2] << 8 | frame[3])
                        ? Rtu.Seal(new byte[] { frame[0], (byte)(frame[1] | 128), 2 }) : null;
                    return wire;
                });
                var motion = new MotionController(config, bus, _ => { });
                motion.Initialize(axis);
                Equal(100 + axis, bus.Read(axis, 0x0006)[0], "Selected drive's U16 JSON value is written without applying Factor");
                Equal(axis == 7 ? 0 : (long)uint.MaxValue - axis, bus.ReadU32(axis, 0x0002), "Selected drive's U32 value and word order are preserved");
                Equal(-3, bus.ReadI16(axis, 0x0500), "I16 keeps its sign");
                Equal(-123456789L - axis, bus.ReadU32(axis, 0x0608, true), "I32 keeps its sign and word order");
                Equal(0L, bus.ReadU32(axis, 0x060a, true), "Zero differing from a negative default still uses a two-register write");
                Equal(axis == 4 ? 0 : 1, bus.Read(axis, 0x0022)[0], "Non-default JSON value overrides the common INI parameter");
                Equal(1, wires[axis].Frames.Count(frame => frame[1] == 6 && (frame[2] << 8 | frame[3]) == 0x0022), "The overridden common parameter is written only once");
                Check(!wires[axis].Frames.Any(frame => (frame[1] == 6 || frame[1] == 16) && (frame[2] << 8 | frame[3]) == 0x0120), "Values equal to Default are not included");
                Check(!wires[axis].Frames.Any(frame => (frame[1] == 6 || frame[1] == 16) && readOnlyAddresses.Contains(frame[2] << 8 | frame[3])), "INIT never writes feedback/status registers, including the reported C1B.12 value");
                Check(wires.Values.Distinct().SelectMany(wire => wire.Frames).All(frame => frame[0] == axis), "INIT does not address other drives");
                Equal(0, bus.Read(axis, 0x0a05)[0], "The existing ELSE finalization remains unchanged");
            }
            Equal(unchanged, File.ReadAllText(path), "INIT leaves the JSON catalogue and actual values unchanged");
            // A difference belonging only to another drive must not be copied.
            actual("C01.20", 7, 123); Json.Save(path, document);
            using (var bus = new Modbus(config))
            {
                var wires = Wires(bus);
                new MotionController(config, bus, _ => { }).Initialize(4);
                Equal(0, bus.Read(4, 0x0120)[0], "Another drive's non-default value is ignored");
            }
            actual("C01.20", 7, 0); Json.Save(path, document);
            Equal(unchanged, File.ReadAllText(path), "INIT leaves the JSON catalogue and actual values unchanged");

            // Validate the entire requested list before SetParameters sends any
            // parameter writes; PrepareParameters may already switch servo off.
            foreach (string invalid in new[] { "width", "drive", "type", "key" })
            {
                var damaged = Json.Decode<Dictionary<string, object>>(unchanged);
                var damagedParameters = (Dictionary<string, object>)damaged["parameters"];
                var entry = (Dictionary<string, object>)damagedParameters["C1B.1E"];
                var values = (Dictionary<string, object>)entry["actualValues"];
                values["4"] = invalid == "width" ? 65536 : 0;
                if (invalid == "drive") values.Remove("4");
                if (invalid == "type") entry["dataType"] = "F16";
                if (invalid == "key") { damagedParameters.Remove("C1B.1E"); damagedParameters["invalid"] = entry; }
                Json.Save(path, damaged);
                using (var bus = new Modbus(config))
                {
                    var wires = Wires(bus);
                    Throws<InvalidDataException>(() => new MotionController(config, bus, _ => { }).Initialize(4), "Reject malformed JSON entry: " + invalid);
                    Check(wires.Values.Distinct().SelectMany(wire => wire.Frames).Where(frame => frame[1] == 6 || frame[1] == 16).All(frame => (frame[2] << 8 | frame[3]) == 0x0411 && frame[4] == 0 && frame[5] == 0), "Invalid JSON causes no partial parameter writes");
                }
            }
        }
    }
}
