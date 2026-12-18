using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace SimHub2SimRig.Shared
{
    public static class A6ParameterFiles
    {
        public const string LocalFileName = "A6.json";
        public const string TemplateFileName = "A6.template.json";

        public static string EnsureLocal(string root)
        {
            string directory = Path.Combine(root, "INI");
            string path = Path.Combine(directory, LocalFileName);
            if (File.Exists(path)) return path;

            string template = Path.Combine(directory, "Templates", TemplateFileName);
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.Copy(template, temporary);
                File.SetAttributes(temporary, File.GetAttributes(temporary) & ~FileAttributes.ReadOnly);
                var data = Json.Read<A6SetupData>(temporary);
                if (data == null || data.MaxDrives != 7 || data.Parameters == null || data.Parameters.Count == 0 || data.ParameterCount != data.Parameters.Count)
                    throw new InvalidDataException("Invalid A6 parameter catalogue");
                foreach (var pair in data.Parameters)
                {
                    var p = pair.Value;
                    if (!Regex.IsMatch(pair.Key, @"^C[0-9A-F]{2}\.[0-9A-F]{2}$") || p == null || p.Factor <= 0 || p.Unit == null ||
                        !new[] { "I16", "U16", "I32", "U32" }.Contains(p.DataType) || p.ValueRangeFrom > p.ValueRangeTo || p.Default < p.ValueRangeFrom || p.Default > p.ValueRangeTo ||
                        p.ActualValues == null || p.ActualValues.Count != 7 || Enumerable.Range(1, 7).Any(drive => !p.ActualValues.ContainsKey(drive.ToString(CultureInfo.InvariantCulture))))
                        throw new InvalidDataException("Invalid A6 parameter catalogue");
                }
                // Publish a complete file atomically. Another HMI/COM instance
                // may win this race; its local file must never be overwritten.
                try { File.Move(temporary, path); }
                catch (IOException) { if (!File.Exists(path)) throw; }
                return path;
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }
}
