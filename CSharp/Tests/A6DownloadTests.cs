using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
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
        static string PrepareA6()
        {
            string isolated = Prepare(root);
            File.Copy(Path.Combine(root, "INI", "A6.json"), Path.Combine(isolated, "INI", "A6.json"));
            // Hardware downloads can change the repository's actual readings.
            // Make only the isolated test copy deterministic, keeping catalogue
            // definitions and the user's real readings in the source untouched.
            string path = Path.Combine(isolated, "INI", "A6.json");
            var document = Json.Read<Dictionary<string, object>>(path);
            foreach (var value in ((Dictionary<string, object>)document["parameters"]).Values)
            {
                var parameter = (Dictionary<string, object>)value;
                var actual = (Dictionary<string, object>)parameter["actualValues"];
                foreach (string drive in actual.Keys.ToArray()) actual[drive] = parameter["default"];
                parameter.Remove("readErrors");
            }
            Json.Save(path, document);
            return isolated;
        }

        static void A6DownloadBackend()
        {
            foreach (bool high in new[] { false, true })
            {
                string isolated = PrepareA6(), path = Path.Combine(isolated, "INI", "A6.json");
                var original = Json.Read<A6SetupData>(path);
                var wires = new Dictionary<int, VirtualWire>();
                Func<BusConfig, IWire> factory = b => {
                    var wire = new VirtualWire(b.Axes, high);
                    foreach (int axis in b.Axes)
                    {
                        wires[axis] = wire;
                        foreach (var pair in original.Parameters)
                        {
                            int address = int.Parse(pair.Key.Substring(1, 2) + pair.Key.Substring(4, 2), NumberStyles.HexNumber);
                            long value = pair.Value.Default;
                            int[] words = pair.Value.DataType.EndsWith("32") ? Rtu.Words(value, high) : new[] { unchecked((ushort)value) + 0 };
                            for (int i = 0; i < words.Length; i++) wire.Set(axis, address + i, words[i]);
                        }
                        wire.Set(axis, 0x0a06, high ? 1 : 0);
                    }
                    return wire;
                };
                using (var engine = new Engine(new Configuration(isolated), true, factory))
                {
                    string session = Guid.NewGuid().ToString("N");
                    Func<string, string, int, Reply> call = (operation, group, drive) => engine.Handle(new Request { HmiSession = session, Operation = operation, ParameterGroup = group, Drive = drive });
                    Throws<InvalidOperationException>(() => call("a6.parameters.download", "ALL", 1), "Download requires the setup motion interlock");
                    var connectedField = typeof(Engine).GetField("connected", BindingFlags.Instance | BindingFlags.NonPublic);
                    connectedField.SetValue(engine, true);
                    Throws<InvalidOperationException>(() => call("a6.setup.open", null, 0), "Backend rejects opening while SimHub is connected");
                    connectedField.SetValue(engine, false);
                    call("a6.setup.open", null, 0);
                    Check(engine.Snapshot().A6Setup, "COM acknowledges setup interlock before dialog opens");
                    Throws<InvalidOperationException>(() => engine.Handle(new Request { HmiSession = Guid.NewGuid().ToString("N"), Operation = "a6.setup.open" }), "Another live HMI cannot take ownership");
                    Throws<InvalidOperationException>(() => call("a6.parameters.download", "CFF", 2), "Unknown groups are rejected");
                    Throws<InvalidOperationException>(() => call("a6.parameters.download", "ALL", 8), "Invalid drive is rejected");
                    Equal("finished", call("a6.parameters.download", "ALL", 2).Message, "ALL download replies only after saving");
                    var loaded = Json.Read<A6SetupData>(path);
                    Equal(original.Parameters.Count, loaded.Parameters.Count, "ALL downloads preserve the entire catalogue");
                    foreach (var pair in original.Parameters)
                    {
                        long expected = pair.Key == "C0A.06" ? (high ? 1 : 0) : pair.Value.Default;
                        Equal(expected, loaded.Parameters[pair.Key].ActualValues["2"], "Correct signed/unsigned register width and order for " + pair.Key);
                        Equal(pair.Value.ActualValues["1"], loaded.Parameters[pair.Key].ActualValues["1"], "Other drives are untouched: " + pair.Key);
                    }
                    Check(wires.Values.Distinct().SelectMany(wire => wire.Frames).All(frame => frame[1] == 3), "Downloading only reads registers and never writes to the drive");
                    var wire2 = wires[2];
                    wire2.Set(2, 0x0000, 5);
                    int[] unsigned = Rtu.Words(uint.MaxValue, high);
                    wire2.Set(2, 0x0002, unsigned[0]); wire2.Set(2, 0x0003, unsigned[1]);
                    call("a6.parameters.download", "C00", 2);
                    loaded = Json.Read<A6SetupData>(path);
                    Equal(5L, loaded.Parameters["C00.00"].ActualValues["2"], "Selected group is refreshed");
                    Equal((long)uint.MaxValue, loaded.Parameters["C00.02"].ActualValues["2"], "Unsigned 32-bit maximum survives JSON persistence");
                    Equal(original.Parameters["C01.20"].Default, loaded.Parameters["C01.20"].ActualValues["2"], "Unselected groups retain previous readings");
                    wire2.Set(2, 0x0500, unchecked((ushort)-3));
                    call("a6.parameters.download", "C05", 2);
                    Equal(-3L, Json.Read<A6SetupData>(path).Parameters["C05.00"].ActualValues["2"], "Signed 16-bit values retain their sign");
                    int[] negative = Rtu.Words(-123456789, high);
                    wire2.Set(2, 0x0608, negative[0]); wire2.Set(2, 0x0609, negative[1]);
                    call("a6.parameters.download", "C06", 2);
                    Equal(-123456789L, Json.Read<A6SetupData>(path).Parameters["C06.08"].ActualValues["2"], "Signed 32-bit values retain their sign");
                    string beforeFailure = File.ReadAllText(path);
                    wire2.Override = frame => { if (frame[1] == 3 && (frame[2] << 8 | frame[3]) == 0x0006) throw new IOException("Download test read failure"); return null; };
                    Throws<IOException>(() => call("a6.parameters.download", "C00", 2), "Read failure is returned to HMI");
                    Equal(beforeFailure, File.ReadAllText(path), "A partial download never changes the file");
                    Check(!engine.Snapshot().Busy && engine.Snapshot().A6Setup, "Read failure clears busy state but retains the open-dialog motion interlock");
                    wire2.Override = null;
                    wire2.Set(2, 0x061b, 0);
                    wire2.Override = frame => frame[1] == 3 && (frame[2] << 8 | frame[3]) == 0x0617 ? Rtu.Seal(new byte[] { frame[0], 0x83, 2 }) : null;
                    Reply partial = call("a6.parameters.download", "C06", 2);
                    Check(partial.Ok && partial.Message == "finished" && partial.SkippedParameters.SequenceEqual(new[] { "C06.17" }), "Illegal address skips only the explicitly unavailable parameter");
                    Equal(original.Parameters.Keys.Count(key => key.StartsWith("C06.")) - 1, partial.ParametersRead, "Partial result reports the count actually read");
                    loaded = Json.Read<A6SetupData>(path);
                    Equal(original.Parameters["C06.17"].Default, loaded.Parameters["C06.17"].ActualValues["2"], "Unavailable parameter keeps its previous value");
                    Equal(2, loaded.Parameters["C06.17"].ReadErrors["2"].ExceptionCode, "Unavailable reading is explicitly recorded for the selected drive");
                    Check(!loaded.Parameters["C06.17"].ReadErrors.ContainsKey("1"), "Read failure does not mark another drive unavailable");
                    Equal(0L, loaded.Parameters["C06.1B"].ActualValues["2"], "Reading continues after the unavailable register");
                    wire2.Override = null; wire2.Set(2, 0x0617, 131);
                    Reply recovered = call("a6.parameters.download", "C06", 2);
                    loaded = Json.Read<A6SetupData>(path);
                    Check(recovered.SkippedParameters.Length == 0 && loaded.Parameters["C06.17"].ReadErrors == null, "Successful retry clears the previous unavailable status");
                    Equal(131L, loaded.Parameters["C06.17"].ActualValues["2"], "Successful retry refreshes the actual value");
                    string preserved = File.ReadAllText(path);
                    foreach (int code in new[] { 1, 3, 4 })
                    {
                        wire2.Override = frame => frame[1] == 3 && (frame[2] << 8 | frame[3]) == 0x0617 ? Rtu.Seal(new byte[] { frame[0], 0x83, (byte)code }) : null;
                        Throws<ModbusException>(() => call("a6.parameters.download", "C06", 2), "Other device exceptions remain fatal");
                        Equal(preserved, File.ReadAllText(path), "Other device exceptions preserve the entire previous snapshot");
                    }
                    wire2.Override = frame => frame[1] == 3 && (frame[2] << 8 | frame[3]) == 0x0617 ? Rtu.Seal(new byte[] { 3, 0x83, 2 }) : null;
                    Throws<ModbusException>(() => call("a6.parameters.download", "C06", 2), "An exception from the wrong drive is not treated as an unsupported parameter");
                    wire2.Override = frame => {
                        if (frame[1] != 3 || (frame[2] << 8 | frame[3]) != 0x0617) return null;
                        var response = Rtu.Seal(new byte[] { frame[0], 0x83, 2 }); response[response.Length - 1] ^= 0xff; return response;
                    };
                    Throws<CrcException>(() => call("a6.parameters.download", "C06", 2), "Corrupted exception replies remain fatal CRC errors");
                    Equal(preserved, File.ReadAllText(path), "Wrong-drive and corrupted responses do not alter the snapshot");
                    wire2.Override = frame => frame[1] == 3 && (frame[2] << 8 | frame[3]) != 0x0a06 ? Rtu.Seal(new byte[] { frame[0], 0x83, 2 }) : null;
                    Reply noneRead = call("a6.parameters.download", "C0D", 2);
                    Check(noneRead.ParametersRead == 0 && noneRead.SkippedParameters.Length == original.Parameters.Keys.Count(key => key.StartsWith("C0D.")), "A wholly unsupported group explicitly reports zero readings");
                    wire2.Override = null;
                    string rawJson = File.ReadAllText(path);
                    Check(rawJson.Contains("undocumentedReferences") && rawJson.Contains("Position reference overlapping average filter time constant A") && rawJson.Contains("dataType"), "Catalogue metadata and names survive downloads");
                    var initializedField = typeof(Engine).GetField("initialized", BindingFlags.Instance | BindingFlags.NonPublic);
                    initializedField.SetValue(engine, true);
                    try
                    {
                        int[] previous = engine.Snapshot().LatestPositions;
                        engine.Dispatch("START;POSITIONS 90000 90000 90000 90000 90000 90000 90000");
                        Check(engine.Snapshot().LatestPositions.SequenceEqual(previous) && !engine.GameRunning, "Open setup discards SimHub positions and recording activation");
                        Check(!engine.HandlePosition(1, 90000), "Direct motion dispatch is blocked while setup is open");
                        Throws<InvalidOperationException>(() => call("maintenance.open", null, 0), "Motion operations cannot bypass the setup interlock");
                        call("a6.setup.close", null, 0);
                        Check(!engine.Snapshot().A6Setup && !engine.HandlePosition(1, 90000), "Closing does not replay cached positions");
                        engine.Dispatch("POSITIONS 90000 90000 90000 90000 90000 90000 90000");
                        Check(engine.HandlePosition(1, 90000, true), "Fresh positions rearm motion after closing");
                    }
                    finally { initializedField.SetValue(engine, false); }
                }
            }
            A6SetupUdpInterlock();
        }

        static void A6SetupUdpInterlock()
        {
            string isolated = PrepareA6();
            int positionWrites = 0;
            Func<BusConfig, IWire> factory = b => {
                var wire = new VirtualWire(b.Axes);
                wire.Override = frame => { if (frame[1] == 16 && (frame[2] << 8 | frame[3]) == 0x1106) Interlocked.Increment(ref positionWrites); return null; };
                return wire;
            };
            var engine = new Engine(new Configuration(isolated), true, factory);
            var initialized = typeof(Engine).GetField("initialized", BindingFlags.Instance | BindingFlags.NonPublic);
            try
            {
                string session = Guid.NewGuid().ToString("N");
                engine.Handle(new Request { HmiSession = session, Operation = "a6.setup.open" });
                engine.Bus.Connect(factory); initialized.SetValue(engine, true); engine.Start();
                int[] before = engine.Snapshot().LatestPositions;
                using (var udp = new UdpClient())
                {
                    byte[] packet = System.Text.Encoding.ASCII.GetBytes("START;POSITIONS 90000 90000 90000 90000 90000 90000 90000");
                    var endpoint = new IPEndPoint(IPAddress.Loopback, engine.Config.Ini.Int("simhub", "udp_port"));
                    udp.Send(packet, packet.Length, endpoint);
                    Until(() => engine.Snapshot().Connected, "UDP receiver still detects SimHub while setup is open");
                    Thread.Sleep(100);
                    Check(engine.Snapshot().LatestPositions.SequenceEqual(before), "Actual UDP positions are discarded while setup is open");
                    Equal(0, Volatile.Read(ref positionWrites), "Running sender never writes a position while setup is open");
                    Check(!engine.GameRunning, "Discarded UDP positions do not start recording");
                    engine.Handle(new Request { HmiSession = session, Operation = "a6.setup.close" });
                    Thread.Sleep(80);
                    Equal(0, Volatile.Read(ref positionWrites), "Closing setup does not replay discarded UDP data");
                    udp.Send(packet, packet.Length, endpoint);
                    Until(() => Volatile.Read(ref positionWrites) > 0, "Only a fresh UDP packet resumes sender movement after closing");
                }
            }
            finally { engine.RequestShutdown(); initialized.SetValue(engine, false); engine.Dispose(); }
        }

        static void UiUntil(Func<bool> condition, string message, double seconds = 8)
        {
            double until = Timing.Now + seconds;
            while (Timing.Now < until)
            {
                Application.DoEvents();
                if (condition()) { Check(true, message); return; }
                Thread.Sleep(10);
            }
            throw new TimeoutException(message);
        }

        static void A6DownloadUi()
        {
            WithRestoredSynchronizationContext(A6MenuAvailability);
            WithRestoredSynchronizationContext(A6DownloadUiCore);
        }

        static void A6MenuAvailability()
        {
            string isolated = PrepareA6();
            var ui = new UiContext(isolated, "SimHub2SimRig.MissingCom." + Guid.NewGuid().ToString("N"));
            using (var engine = new Engine(new Configuration(isolated), true))
            using (var main = new MainForm(ui))
            {
                ((System.Windows.Forms.Timer)typeof(MainForm).GetField("refresh", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(main)).Stop();
                var menu = main.MainMenuStrip.Items.OfType<ToolStripMenuItem>().Single(item => item.Name == "fileMenu").DropDownItems.OfType<ToolStripMenuItem>().Single(item => item.Name == "a6SetupMenu");
                Check(!menu.Enabled, "Menu remains disabled before the first Com connection");
                var status = engine.Snapshot();
                main.UpdateStatus(status);
                Check(menu.Enabled, "Successful status response enables setup even before initialization");
                var poll = (System.Threading.Tasks.Task)typeof(MainForm).GetMethod("Poll", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(main, null);
                UiUntil(() => poll.IsCompleted, "Failed Com status request finishes");
                poll.GetAwaiter().GetResult();
                Check(!menu.Enabled, "A lost Com connection disables the previously enabled menu");
                main.UpdateStatus(status);
                Check(menu.Enabled, "A new status response restores the menu after reconnection");
                status.Connected = true; main.UpdateStatus(status);
                Check(!menu.Enabled, "SimHub connection still disables setup while Com is available");
            }
        }

        static void A6DownloadUiCore()
        {
            string isolated = PrepareA6(), path = Path.Combine(isolated, "INI", "A6.json");
            string pipe = "SimHub2SimRig.A6DownloadTest." + Guid.NewGuid().ToString("N");
            using (var started = new ManualResetEventSlim())
            using (var release = new ManualResetEventSlim())
            {
                bool failRead = false, unavailableRead = false;
                Func<BusConfig, IWire> factory = b => {
                    var wire = new VirtualWire(b.Axes);
                    if (b.Axes.Contains(3)) wire.Set(3, 0x0120, 321);
                    wire.Override = frame => {
                        if (unavailableRead && frame[1] == 3 && (frame[2] << 8 | frame[3]) == 0x0120) return Rtu.Seal(new byte[] { frame[0], 0x83, 2 });
                        if (frame[1] == 3 && (frame[2] << 8 | frame[3]) == 0x0100)
                        {
                            if (failRead) throw new IOException("Download test read failure");
                            started.Set();
                            if (!release.Wait(5000)) throw new TimeoutException("Test download release timed out");
                        }
                        return null;
                    };
                    return wire;
                };
                using (var engine = new Engine(new Configuration(isolated), true, factory))
                using (var server = new PipeServer(engine, pipe))
                {
                    server.Start(); var ui = new UiContext(isolated, pipe);
                    using (var main = new MainForm(ui))
                    {
                        var files = main.MainMenuStrip.Items.OfType<ToolStripMenuItem>().Single(item => item.Name == "fileMenu");
                        var menu = files.DropDownItems.OfType<ToolStripMenuItem>().Single(item => item.Name == "a6SetupMenu");
                        var status = engine.Snapshot(); status.Connected = true; main.UpdateStatus(status);
                        Check(!menu.Enabled, "Menu is disabled while SimHub is connected");
                        status.Connected = false; main.UpdateStatus(status);
                        Check(menu.Enabled, "Menu is enabled with SimHub disconnected");
                        menu.PerformClick();
                        A6SetupForm dialog = null;
                        using (var timer = new System.Windows.Forms.Timer { Interval = 20 })
                        {
                            Exception failure = null; int stage = 0, busyTicks = 0;
                            timer.Tick += (s, e) => {
                                // Async menu opening enters a nested modal message
                                // loop; this timer drives the actual dialog there.
                                try
                                {
                                    dialog = main.OwnedForms.OfType<A6SetupForm>().SingleOrDefault();
                                    if (dialog == null) return;
                                    var controls = Descendants(dialog).ToArray();
                                    var group = controls.OfType<ComboBox>().Single(c => c.Name == "parameterGroupFilter");
                                    var drive = controls.OfType<ComboBox>().Single(c => c.Name == "downloadDriveSelector");
                                    var button = controls.OfType<Button>().Single(c => c.Name == "downloadParameters");
                                    if (stage == 0)
                                    {
                                        Check(engine.Snapshot().A6Setup, "COM blocks positions before the actual dialog opens");
                                        var update = typeof(MainForm).GetMethod("UpdateInitializationControls", BindingFlags.Instance | BindingFlags.NonPublic);
                                        foreach (bool initialized in new[] { false, true, false })
                                        {
                                            update.Invoke(main, new object[] { initialized, false });
                                            Check(dialog.Enabled && group.Enabled, "Offline initialization changes keep the setup usable");
                                        }
                                        Equal(7, drive.Items.Count, "All seven drives can be selected");
                                        Check(button.Image != null && button.Text.Length == 0 && button.AccessibleName.Length > 0, "Download uses an accessible icon without visible text");
                                        group.SelectedItem = "C01"; drive.SelectedItem = 3;
                                        controls.OfType<CheckBox>().Single(c => c.Name == "editedChangedOnlyFilter").Checked = true;
                                        stage = 1; button.PerformClick();
                                    }
                                    else if (stage == 1 && started.IsSet)
                                    {
                                        Check(!button.Enabled && !drive.Enabled && !group.Enabled && dialog.UseWaitCursor, "Download freezes controls with a wait cursor");
                                        dialog.Close(); Check(!dialog.IsDisposed && dialog.Visible, "Busy download cannot be closed prematurely");
                                        if (++busyTicks >= 3) { stage = 2; release.Set(); }
                                    }
                                    else if (stage == 2 && button.Enabled)
                                    {
                                        Check(!dialog.UseWaitCursor && drive.Enabled && group.Enabled, "Completion unfreezes the dialog");
                                        var grid = controls.OfType<DataGridView>().Single();
                                        var row = grid.Rows.Cast<DataGridViewRow>().Single(r => (string)r.Cells[0].Value == "C01.20");
                                        Equal(32.1m, Convert.ToDecimal(row.Cells["actualValue3"].Value), "HMI reloads and scales the downloaded drive from A6.json");
                                        Equal(0L, Convert.ToInt64(row.Cells["actualValue1"].Value), "Other drives are unchanged");
                                        Equal("C01", (string)group.SelectedItem, "Group selection survives reload");
                                        Equal(3, (int)drive.SelectedItem, "Drive selection survives reload");
                                        Check(controls.OfType<CheckBox>().Single(c => c.Name == "editedChangedOnlyFilter").Checked && row.Visible, "Changed-only filter is preserved and reapplied after a download");
                                        Equal(321L, Json.Read<A6SetupData>(path).Parameters["C01.20"].ActualValues["3"], "Completion follows atomic persistence");
                                        stage = 3; unavailableRead = true; button.PerformClick();
                                    }
                                    else if (stage == 3)
                                    {
                                        var error = Application.OpenForms.Cast<Form>().SingleOrDefault(window => window.Name == "languageMessageDialog");
                                        if (error == null) return;
                                        Check(button.Enabled && !dialog.UseWaitCursor, "Partial download restores controls before showing its summary");
                                        Equal(ui.F("A6Setup", "download_partial", "read", 56, "drive", 3, "skipped", 1, "parameters", "C01.20"), Descendants(error).OfType<Label>().Single().Text, "Partial download warning explicitly identifies the skipped parameter and counts");
                                        var row = controls.OfType<DataGridView>().Single().Rows.Cast<DataGridViewRow>().Single(r => (string)r.Cells[0].Value == "C01.20");
                                        Check(Convert.ToDecimal(row.Cells["actualValue3"].Value) == 32.1m && row.Cells["actualValue3"].ErrorText.Contains("C01.20"), "Skipped reading keeps the previous scaled value and exposes an explicit cell diagnostic");
                                        error.DialogResult = DialogResult.OK; error.Close();
                                        stage = 4; unavailableRead = false; failRead = true; button.PerformClick();
                                    }
                                    else if (stage == 4)
                                    {
                                        var error = Application.OpenForms.Cast<Form>().SingleOrDefault(window => window.Name == "languageMessageDialog");
                                        if (error == null) return;
                                        Check(button.Enabled && !dialog.UseWaitCursor, "Failed download restores controls before showing the error");
                                        error.DialogResult = DialogResult.OK; error.Close();
                                        stage = 5; dialog.Close();
                                    }
                                }
                                catch (Exception ex) { failure = ex; release.Set(); if (dialog != null) dialog.Close(); stage = 5; }
                            };
                            timer.Start();
                            UiUntil(() => stage == 5 && !engine.Snapshot().A6Setup, "Menu workflow releases the COM interlock after closing", 15);
                            timer.Stop();
                            if (failure != null) throw failure;
                        }
                    }
                }
            }
        }
    }
}
