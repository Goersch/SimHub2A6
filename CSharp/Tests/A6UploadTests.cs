using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using SimHub2SimRig.Com;
using SimHub2SimRig.HMI;
using SimHub2SimRig.Shared;

namespace SimHub2SimRig.Tests
{
    public static partial class TestProgram
    {
        static void A6UploadBackend()
        {
            foreach (bool high in new[] { false, true })
            foreach (int initialStatus in new[] { 0, 1 })
            {
                string isolated = PrepareA6(), path = Path.Combine(isolated, "INI/A6.json");
                var wires = new Dictionary<int, VirtualWire>();
                Func<BusConfig, IWire> factory = b => {
                    var wire = new VirtualWire(b.Axes);
                    foreach (int drive in b.Axes)
                    {
                        wires[drive] = wire;
                        wire.Set(drive, 0x0a06, (drive == 4 ? high : !high) ? 1 : 0);
                        wire.Set(drive, 0x0401, initialStatus);
                    }
                    return wire;
                };
                using (var engine = new Engine(new Configuration(isolated), true, factory))
                {
                    string session = Guid.NewGuid().ToString("N");
                    Func<A6ParameterValue[], Reply> upload = values => engine.Handle(new Request {
                        HmiSession = session, Operation = "a6.parameters.upload", Drive = 4, Parameters = values
                    });
                    var valuesToWrite = new[] {
                        new A6ParameterValue { Address = 0x0006, Value = 180 },
                        new A6ParameterValue { Address = 0x0120, Value = 11 },
                        new A6ParameterValue { Address = 0x0304, Value = uint.MaxValue, Is32Bit = true },
                        new A6ParameterValue { Address = 0x0608, Value = int.MinValue, Is32Bit = true },
                        new A6ParameterValue { Address = 0x0500, Value = -3 }
                    };
                    Throws<InvalidOperationException>(() => upload(valuesToWrite), "Upload requires an owned setup interlock");
                    engine.Handle(new Request { HmiSession = session, Operation = "a6.setup.open" });
                    Throws<InvalidOperationException>(() => engine.Handle(new Request { HmiSession = Guid.NewGuid().ToString("N"), Operation = "a6.parameters.upload", Drive = 4, Parameters = valuesToWrite }), "Another HMI cannot upload into the owned setup");
                    engine.Bus.Connect(factory);
                    engine.Bus.HighFirst(1); // Prime a different drive with the opposite word order.
                    foreach (var wire in wires.Values.Distinct()) wire.Frames.Clear();
                    string original = File.ReadAllText(path);
                    Reply reply = upload(valuesToWrite);
                    Check(reply.Ok && reply.Message == "finished" && reply.ParametersWritten == valuesToWrite.Length, "Upload acknowledges only after completing the sequence and persistence");
                    var frames = wires[4].Frames.Select(Hex).ToArray();
                    var expected = new[] {
                        Rtu.Read(4, 0x0401), Rtu.Write(4, 0x0411, 0),
                        Rtu.Write(4, 0x0006, 180), Rtu.Write(4, 0x0120, 11),
                        Rtu.Read(4, 0x0a06), Rtu.Multi(4, 0x0304, Rtu.Words(uint.MaxValue, high)),
                        Rtu.Multi(4, 0x0608, Rtu.Words(int.MinValue, high)), Rtu.Write(4, 0x0500, -3),
                        Rtu.Write(4, 0x0a05, 0), Rtu.Write(4, 0x0411, initialStatus)
                    }.Select(Hex).ToArray();
                    Check(frames.SequenceEqual(expected), "Prepare, raw SetParameters and Finalize(save=false,init=false) execute in exact order using the selected drive's word order");
                    Check(wires.Values.Distinct().SelectMany(wire => wire.Frames).All(frame => frame[0] == 4), "Upload addresses only the selected drive");
                    var persisted = Json.Read<A6SetupData>(path);
                    foreach (var value in valuesToWrite)
                    {
                        string key = string.Format("C{0:X2}.{1:X2}", value.Address >> 8, value.Address & 255);
                        Equal(value.Value, persisted.Parameters[key].ActualValues["4"], "Uploaded raw value is persisted: " + key);
                    }
                    var expectedDocument = Json.Decode<Dictionary<string, object>>(original);
                    foreach (var value in valuesToWrite)
                    {
                        string key = string.Format("C{0:X2}.{1:X2}", value.Address >> 8, value.Address & 255);
                        ((Dictionary<string, object>)((Dictionary<string, object>)((Dictionary<string, object>)expectedDocument["parameters"])[key])["actualValues"])["4"] = value.Value;
                    }
                    Equal(Json.Encode(expectedDocument), File.ReadAllText(path), "Only uploaded values on the selected drive change; metadata and other drives stay intact");
                    Check(!engine.Snapshot().Busy && engine.Snapshot().A6Setup, "Successful upload releases busy state while keeping motion interlocked");
                    foreach (var invalid in new[] {
                        new A6ParameterValue[0], new A6ParameterValue[] { null },
                        new[] { new A6ParameterValue { Address = 0x0006, Value = 12001 } },
                        new[] { new A6ParameterValue { Address = 0x0006, Value = 180, Is32Bit = true } },
                        new[] { valuesToWrite[0], valuesToWrite[0] },
                        new[] { new A6ParameterValue { Address = 0x0a00, Value = 4 } },
                        new[] { valuesToWrite[0], new A6ParameterValue { Address = 0x1b12, Value = -1310720, Is32Bit = true } }
                    })
                    {
                        int before = wires.Values.Distinct().Sum(wire => wire.Frames.Count);
                        Throws<Exception>(() => upload(invalid), "Invalid upload lists are rejected before PrepareParameters");
                        Equal(before, wires.Values.Distinct().Sum(wire => wire.Frames.Count), "Rejected upload sends no drive commands");
                    }
                    foreach (int failedAddress in new[] { 0x0120, 0x0a05 })
                    {
                        string before = File.ReadAllText(path);
                        wires[4].Override = frame => {
                            if (frame[1] == 6 && (frame[2] << 8 | frame[3]) == failedAddress) throw new IOException("Upload test write failure");
                            return null;
                        };
                        Throws<IOException>(() => upload(valuesToWrite), "A SetParameters or Finalize failure reaches the HMI");
                        Equal(before, File.ReadAllText(path), "Failed upload leaves A6.json unchanged");
                        Check(!engine.Snapshot().Busy && engine.Snapshot().A6Setup, "Failure releases busy state and retains motion interlock");
                        wires[4].Override = null;
                    }
                    // A value restored to Default is still a valid edited upload.
                    upload(new[] { new A6ParameterValue { Address = 0x0006, Value = persisted.Parameters["C00.06"].Default } });
                    Equal(persisted.Parameters["C00.06"].Default, Json.Read<A6SetupData>(path).Parameters["C00.06"].ActualValues["4"], "An edit restoring Default is written and persisted");
                }
            }
        }

        static void A6UploadUi()
        {
            WithRestoredSynchronizationContext(A6UploadUiCore);
        }

        static void A6UploadUiCore()
        {
            string isolated = PrepareA6(), path = Path.Combine(isolated, "INI/A6.json");
            string languagePath = Path.Combine(isolated, "INI/Language.ini");
            File.WriteAllText(languagePath, System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(languagePath), @"(?m)^upload_failed = [^\r\n]*", "upload_failed = Translated upload failure: {error}"));
            string pipe = "SimHub2SimRig.A6UploadTest." + Guid.NewGuid().ToString("N");
            using (var entered = new ManualResetEventSlim())
            using (var release = new ManualResetEventSlim())
            {
                bool failWrite = false;
                Func<BusConfig, IWire> factory = b => {
                    var wire = new VirtualWire(b.Axes);
                    wire.Override = frame => {
                        if (frame[1] == 6 && (frame[2] << 8 | frame[3]) == 0x0006)
                        {
                            entered.Set();
                            if (!release.Wait(5000)) throw new TimeoutException("Upload test release timed out");
                            if (failWrite) throw new IOException("Upload test write failure");
                        }
                        return null;
                    };
                    return wire;
                };
                using (var engine = new Engine(new Configuration(isolated), true, factory))
                using (var server = new PipeServer(engine, pipe))
                {
                    server.Start(); var ui = new UiContext(isolated, pipe);
                    var opening = ui.Call(new Request { Operation = "a6.setup.open" });
                    UiUntil(() => opening.IsCompleted, "Upload test opens the setup interlock"); opening.GetAwaiter().GetResult();
                    using (var form = new A6SetupForm(ui))
                    {
                        form.Show(); Application.DoEvents();
                        var grid = Descendants(form).OfType<DataGridView>().Single();
                        var drive = Descendants(form).OfType<ComboBox>().Single(control => control.Name == "downloadDriveSelector");
                        var group = Descendants(form).OfType<ComboBox>().Single(control => control.Name == "parameterGroupFilter");
                        var upload = Descendants(form).OfType<Button>().Single(control => control.Name == "uploadParameters");
                        var download = Descendants(form).OfType<Button>().Single(control => control.Name == "downloadParameters");
                        Action clickUpload = () => {
                            // DoEvents restores its previous context. At each async
                            // entry use the UI dispatcher supplied by ShowDialog in HMI.
                            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                            upload.PerformClick();
                        };
                        Func<string, DataGridViewRow> rowFor = key => grid.Rows.Cast<DataGridViewRow>().Single(row => (string)row.Cells[0].Value == key);
                        Action<string, int, decimal> edit = (key, motor, value) => {
                            grid.CurrentCell = rowFor(key).Cells["actualValue" + motor]; grid.BeginEdit(true);
                            ((DataGridViewTextBoxEditingControl)grid.EditingControl).Text = value.ToString(CultureInfo.CurrentCulture);
                            Check((bool)typeof(A6SetupForm).GetMethod("CommitEdit", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(form, null), "Upload test commits a valid scaled edit");
                            Application.DoEvents();
                        };
                        edit("C00.06", 4, 1.8m); edit("C00.06", 2, 1.9m); edit("C01.20", 4, 1.1m);
                        drive.SelectedItem = 4; group.SelectedItem = "C01";
                        string before = File.ReadAllText(path);
                        clickUpload();
                        UiUntil(() => entered.IsSet, "Upload reaches the selected drive");
                        Check(!upload.Enabled && !download.Enabled && !drive.Enabled && !group.Enabled && form.UseWaitCursor, "Upload freezes the whole dialog and shows the wait cursor");
                        Check(engine.Snapshot().Busy && engine.Snapshot().Activity == "Parameter upload", "COM reports the upload operation as busy");
                        Equal(before, File.ReadAllText(path), "JSON is not saved before writes finish");
                        form.Close(); Check(form.Visible && !form.IsDisposed, "An active upload prevents closing the dialog");
                        release.Set();
                        UiUntil(() => download.Enabled && !form.UseWaitCursor, "Upload completes and releases the dialog");
                        Check(!upload.Enabled, "Successful upload disables the selected drive's button");
                        Equal(180L, Json.Read<A6SetupData>(path).Parameters["C00.06"].ActualValues["4"], "Upload includes edits hidden by the group filter");
                        Equal(11L, Json.Read<A6SetupData>(path).Parameters["C01.20"].ActualValues["4"], "Scaled edit is sent as the exact raw register value");
                        Equal(1.8m, Convert.ToDecimal(rowFor("C00.06").Cells["actualValue4"].Value), "Reload displays the persisted raw value through Factor");
                        var isEdited = typeof(A6SetupForm).GetMethod("IsEdited", BindingFlags.Static | BindingFlags.NonPublic);
                        Check(!(bool)isEdited.Invoke(null, new object[] { rowFor("C00.06"), 8 }), "Uploaded values lose the red edited state");
                        Equal(1.9m, Convert.ToDecimal(rowFor("C00.06").Cells["actualValue2"].Value), "Reload preserves pending edits on another drive");
                        Equal(100L, Json.Read<A6SetupData>(path).Parameters["C00.06"].ActualValues["2"], "Another drive's pending edits are not persisted");
                        drive.SelectedItem = 2; Check(upload.Enabled, "Other drive's retained edit can still be uploaded");
                        drive.SelectedItem = 4; group.SelectedIndex = 0;
                        edit("C00.06", 4, 1m); // Restore Default, while still differing from the loaded 1.8.
                        failWrite = true;
                        bool errorSeen = false; Exception failure = null;
                        using (var timer = new System.Windows.Forms.Timer { Interval = 20 })
                        {
                            timer.Tick += (s, e) => {
                                var error = Application.OpenForms.Cast<Form>().SingleOrDefault(window => window.Name == "languageMessageDialog");
                                if (error == null) return;
                                timer.Stop();
                                try
                                {
                                    Check(upload.Enabled && download.Enabled && !form.UseWaitCursor, "Failure releases controls and preserves the retry button");
                                    Check(Descendants(error).OfType<Label>().Single().Text.Contains("Upload test write failure"), "Upload failure exposes the external diagnostic");
                                    Check(Descendants(error).OfType<Label>().Single().Text.StartsWith("Translated upload failure: ", StringComparison.Ordinal), "The actual upload error dialog uses the configured language wrapper");
                                }
                                catch (Exception ex) { failure = ex; }
                                finally { errorSeen = true; error.DialogResult = DialogResult.OK; error.Close(); }
                            };
                            timer.Start(); before = File.ReadAllText(path); clickUpload();
                            UiUntil(() => errorSeen, "Failed upload shows a recoverable error");
                            if (failure != null) throw failure;
                        }
                        Equal(before, File.ReadAllText(path), "Failed upload does not acknowledge edits in JSON");
                        Check((bool)isEdited.Invoke(null, new object[] { rowFor("C00.06"), 8 }), "Failed upload retains the red edited state");
                        failWrite = false; clickUpload();
                        UiUntil(() => !form.UseWaitCursor && !upload.Enabled, "Successful retry disables Upload");
                        Equal(100L, Json.Read<A6SetupData>(path).Parameters["C00.06"].ActualValues["4"], "Retry can upload an edit restoring Default");
                        form.Close();
                    }
                }
            }
        }
    }
}
