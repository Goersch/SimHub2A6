using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using SimHub2SimRig.Com;
using SimHub2SimRig.HMI;
using SimHub2SimRig.Shared;

namespace SimHub2SimRig.Tests
{
    public static partial class TestProgram
    {
        static void A6FirstRun()
        {
            WithRestoredSynchronizationContext(A6FirstRunCore);
        }

        static void A6FirstRunCore()
        {
            string directory = Prepare(root), path = Path.Combine(directory, "INI", A6ParameterFiles.LocalFileName);
            string template = Path.Combine(directory, "INI", "Templates", A6ParameterFiles.TemplateFileName);
            var defaults = Json.Read<A6SetupData>(template);
            Equal(defaults.ParameterCount, defaults.Parameters.Count, "Versioned template has a consistent catalogue count");
            foreach (var parameter in defaults.Parameters.Values)
            {
                Check(parameter.ActualValues.Count == 7 && parameter.ActualValues.Values.All(value => value == parameter.Default), "Template contains only defaults for all seven drives");
                Check(parameter.ReadErrors == null || parameter.ReadErrors.Count == 0, "Template contains no machine-specific read errors");
            }
            File.Delete(path);
            var ui = new UiContext(directory);
            Check(File.Exists(path), "First HMI context creates the missing local A6.json");
            Check(File.ReadAllBytes(template).SequenceEqual(File.ReadAllBytes(path)), "First-run file is copied from the versioned template");
            using (var form = new A6SetupForm(ui))
            {
                Equal(defaults.ParameterCount, Descendants(form).OfType<DataGridView>().Single().Rows.Count, "First-run catalogue opens directly in A6 Setup");
                Check(!Descendants(form).OfType<Button>().Single(control => control.Name == "uploadParameters").Enabled, "Template defaults do not count as edited drive values");
            }
            File.Delete(path);
            using (var form = new A6SetupForm(ui))
                Check(File.Exists(path), "Opening setup recreates a file deleted after HMI startup");

            var document = Json.Read<Dictionary<string, object>>(path);
            var inertia = (Dictionary<string, object>)((Dictionary<string, object>)document["parameters"])["C00.06"];
            ((Dictionary<string, object>)inertia["actualValues"])["4"] = 180;
            Json.Save(path, document);
            byte[] existing = File.ReadAllBytes(path);
            File.WriteAllText(template, "{}");
            FileAttributes attributes = File.GetAttributes(path);
            try
            {
                File.SetAttributes(path, attributes | FileAttributes.ReadOnly);
                A6ParameterFiles.EnsureLocal(directory);
                new UiContext(directory);
                Check(existing.SequenceEqual(File.ReadAllBytes(path)), "Existing drive values are never replaced, even with an invalid template");
                Check((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0, "Existing file attributes are preserved");
            }
            finally { File.SetAttributes(path, attributes); }
            File.Delete(template);
            A6ParameterFiles.EnsureLocal(directory);
            Check(existing.SequenceEqual(File.ReadAllBytes(path)), "Existing installations do not require a template to reopen");

            File.Delete(path);
            Throws<FileNotFoundException>(() => new UiContext(directory), "Missing template reports a recoverable file error");
            Check(!File.Exists(path) && Directory.GetFiles(Path.GetDirectoryName(path), "*.tmp").Length == 0, "Missing template leaves no incomplete local file");
            File.WriteAllText(template, "{}");
            Throws<InvalidDataException>(() => A6ParameterFiles.EnsureLocal(directory), "Invalid template is rejected before publishing the local file");
            Check(!File.Exists(path) && Directory.GetFiles(Path.GetDirectoryName(path), "*.tmp").Length == 0, "Invalid template is cleaned up without leaving an unusable local file");
            File.Copy(Path.Combine(root, "INI", "Templates", A6ParameterFiles.TemplateFileName), template, true);
            FileAttributes templateAttributes = File.GetAttributes(template);
            try
            {
                File.SetAttributes(template, templateAttributes | FileAttributes.ReadOnly);
                A6ParameterFiles.EnsureLocal(directory);
                Check((File.GetAttributes(path) & FileAttributes.ReadOnly) == 0, "A read-only distribution template still produces a writable local file");
            }
            finally { File.SetAttributes(template, templateAttributes); }
            File.Delete(path);
            var tasks = Enumerable.Range(0, 8).Select(_ => Task.Run(() => A6ParameterFiles.EnsureLocal(directory))).ToArray();
            Task.WaitAll(tasks);
            Check(tasks.All(task => task.Result == path), "Concurrent HMI/COM callers all get the same local catalogue");
            Check(File.ReadAllBytes(template).SequenceEqual(File.ReadAllBytes(path)), "Concurrent first starts publish exactly one complete template copy");
            Equal(0, Directory.GetFiles(Path.GetDirectoryName(path), "*.tmp").Length, "Concurrent creation leaves no temporary files");

            File.Delete(path);
            using (var bus = new Modbus(new Configuration(directory)))
            {
                bus.Connect(b => new VirtualWire(b.Axes));
                new MotionController(new Configuration(directory), bus, _ => { }).Initialize(1);
                Check(File.Exists(path), "Standalone COM initialization also creates the missing catalogue");
            }
            foreach (bool upload in new[] { false, true })
            {
                File.Delete(path);
                using (var engine = new Engine(new Configuration(directory), true, b => new VirtualWire(b.Axes)))
                {
                    string session = Guid.NewGuid().ToString("N");
                    engine.Handle(new Request { Operation = "a6.setup.open", HmiSession = session });
                    Reply reply = engine.Handle(new Request {
                        Operation = upload ? "a6.parameters.upload" : "a6.parameters.download", HmiSession = session, Drive = 1, ParameterGroup = "C00",
                        Parameters = upload ? new[] { new A6ParameterValue { Address = 6, Value = 180 } } : null
                    });
                    Check(reply.Ok && File.Exists(path), "COM parameter transfer bootstraps the local file without an HMI context");
                }
            }
        }
    }
}
