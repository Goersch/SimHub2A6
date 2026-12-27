using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using System.Windows.Forms.DataVisualization.Charting;
using SimHub2SimRig.Accelerometer;
using SimHub2SimRig.Shared;
using Sample = SimHub2SimRig.Accelerometer.Sample;

namespace AccelerometerTests
{
    public static partial class Tests
    {
        static PositionTelemetry Targets() { return new PositionTelemetry { UtcUs = (DateTime.UtcNow.Ticks - ClockSync.Epoch.Ticks) / 10, Target = Enumerable.Range(1, 7).Select(a => a * 10.25).ToArray() }; }
        static void Positions(string root)
        {
            string ini = Path.Combine(root, "INI", "Accelerometer.ini"), original = File.ReadAllText(ini);
            try {
                var settings = new Settings(root);
                Check(Enumerable.Range(1, 7).Select(new Language(root).AxisName).SequenceEqual(new[] { "Front", "Center", "Rear", "Front Left", "Front Right", "Rear Right", "Rear Left" }), "Axis names follow the requested seven-axis order");
                Check(settings.ChartAxes.SequenceEqual(new[] { 4, 5, 7, 6 }), "Default chart mapping follows vehicle layout and COM axes 4-7");
                int[] assigned = { 1, 2, 3, 4 };
                settings.SaveChartAxes(assigned); assigned[0] = 6;
                var loaded = new Settings(root);
                Check(loaded.ChartAxes.SequenceEqual(new[] { 1, 2, 3, 4 }), "Exactly one axis per chart survives settings reload without aliasing");
                Check(loaded.Max == settings.Max && loaded.Port == settings.Port, "Axis settings preserve threshold and serial settings");
                Throws(() => settings.SaveChartAxes(new[] { 8, 2, 3, 4 }), "settings_invalid");
                Throws(() => settings.SaveChartAxes(new[] { 1, 1, 3, 4 }), "settings_invalid");
                Throws(() => settings.SaveChartAxes(new[] { 1, 2, 3 }), "settings_invalid");
                File.WriteAllText(ini, File.ReadAllText(ini).Replace("chart_vl_axes = 1", "chart_vl_axes = 1,2,7").Replace("chart_vr_axes = 2", "chart_vr_axes = 1"));
                Check(new Settings(root).ChartAxes.SequenceEqual(new[] { 1, 5, 3, 4 }), "Previous multi-axis or duplicate mappings load as unique single-axis assignments");
                settings.SaveChartAxes(new[] { 1, 2, 3, 4 });
                Throws(() => new PositionSample(new PositionTelemetry { Target = new double[6] }), "positions_invalid");
                var sensorClock = new[] {
                    new Sample { EspUs = 1000000, UtcUs = 20000000, Flags = 1 },
                    new Sample { EspUs = 1500000, UtcUs = 20500000, Flags = 1 }
                };
                long origin = ChartData.PositionOriginUtc(sensorClock, 1500000, 99999999).Value;
                Check(origin == 20500000, "Overlay uses ESP capture UTC instead of UI refresh time");
                var delayed = new[] {
                    new PositionSample(new PositionTelemetry { UtcUs = 20250000, Target = Targets().Target }),
                    new PositionSample(new PositionTelemetry { UtcUs = 20400000, Target = Targets().Target }),
                    new PositionSample(new PositionTelemetry { UtcUs = 20600000, Target = Targets().Target })
                };
                PlotPoint[] aligned = ChartData.PositionPoints(delayed, 5, origin, 10).Where(p => !p.Gap).ToArray();
                Check(aligned.Length == 2 && aligned[0].X == -0.25 && aligned[1].X == -0.1 && aligned.All(p => p.Y == 51.25), "Delayed COM samples retain timestamp alignment and select the assigned axis; future samples stay outside the viewport");
                Check(ChartData.PositionOriginUtc(new[] { new Sample { EspUs = 123 } }, 123, 99999999) == null, "Unsynchronized sensor time does not invent an overlay alignment");
                Check(ChartData.PositionOriginUtc(new Sample[0], 0, 99999999) == 99999999, "COM-only display uses current UTC");
                string path; int captured = 0;
                using (var session = new Session(new Settings(root), new FakeEsp())) {
                    session.Start(); Wait(() => session.Snapshot().Streaming);
                    session.SetRecording(true); Wait(() => session.Snapshot().Recording); path = session.Snapshot().FilePath;
                    using (var monitor = new PositionMonitor(Targets, sample => { session.RecordPositions(sample); Interlocked.Increment(ref captured); })) {
                        Wait(() => Volatile.Read(ref captured) >= 8);
                        PositionSample[] history = monitor.Snapshot();
                        double elapsed = (history.Last().MonotonicUs - history.First().MonotonicUs) / 1000.0;
                        Check(monitor.Available && history.Length >= 8 && elapsed >= 200 && elapsed < 2000, "Independent telemetry polling follows the 50 ms cadence");
                        Check(history.All(s => s.Target.Length == 7), "History contains every COM axis regardless of chart assignment");
                    }
                    session.SetRecording(false); Wait(() => !session.Snapshot().Recording);
                }
                string[] lines = File.ReadAllLines(Path.ChangeExtension(path, ".positions.csv"));
                Check(lines.Length == captured + 1, "Every acquired position is flushed into the companion recording");
                Check(lines[0].Split(';').Skip(2).SequenceEqual(Enumerable.Range(1, 7).Select(a => "TargetPosition" + a)), "Companion CSV labels all seven zero-relative targets");
                Check(lines.Skip(1).All(line => line.Split(';').Skip(2).SequenceEqual(Targets().Target.Select(v => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture)))), "Positions are logged independently of XYZ filters and chart selection");
                string pipeName = "Accelerometer.Positions." + Guid.NewGuid().ToString("N");
                using (var pipe = new System.IO.Pipes.NamedPipeServerStream(pipeName, System.IO.Pipes.PipeDirection.InOut)) {
                    var server = System.Threading.Tasks.Task.Run(() => {
                        pipe.WaitForConnection();
                        using (var reader = new StreamReader(pipe)) using (var writer = new StreamWriter(pipe) { AutoFlush = true }) {
                            var request = Json.Decode<Request>(reader.ReadLine());
                            if (request.Operation != "positions.snapshot" || request.HmiSession != null) throw new Exception("Unexpected position request");
                            writer.WriteLine(Json.Encode(new Reply { Ok = true, Positions = Targets() }));
                        }
                    });
                    Check(PositionMonitor.Read(new ComClient(pipeName)).Target.Length == 7, "Client uses the read-only position endpoint"); server.Wait();
                }
            }
            finally { File.WriteAllText(ini, original); }
        }
        static void PositionUi(string root)
        {
            string ini = Path.Combine(root, "INI", "Accelerometer.ini"), original = File.ReadAllText(ini);
            string catalog = Path.Combine(root, "INI", "Language.ini"), originalCatalog = File.ReadAllText(catalog);
            SetLanguage(catalog, "menu_file", "Translated file operations");
            SetLanguage(catalog, "menu_settings", "Translated accelerometer chart configuration");
            SetLanguage(catalog, "positions", "Translated target positions");
            SetLanguage(catalog, "position_assignment", "Translated target position assignment: choose exactly one of the seven motion axes for each chart. Selecting an assigned axis swaps the two charts. All configuration changes are saved automatically.");
            SetLanguage(catalog, "chart_group", "Translated chart number {number}");
            foreach (string key in new[] { "position_front", "position_center", "position_rear", "position_front_left", "position_front_right", "position_rear_right", "position_rear_left" })
                SetLanguage(catalog, key, "Translated motion position with a long label " + key);
            SetLanguage(catalog, "position_unit", "Translated target position in millimetres");
            SetLanguage(catalog, "position_unit_symbol", "Translated mm");
            SetLanguage(catalog, "axis_x", "Translated X channel");
            SetLanguage(catalog, "axis_y", "Translated Y channel");
            SetLanguage(catalog, "axis_z", "Translated Z channel");
            SetLanguage(catalog, "max", "Translated acceleration warning limit [millimetres per second squared]");
            SetLanguage(catalog, "maxmax", "Translated acceleration alarm limit [millimetres per second squared]");
            SetLanguage(catalog, "sensor_vl", "Translated front left accelerometer with a long title");
            SetLanguage(catalog, "sensor_vr", "Translated front right accelerometer with a long title");
            SetLanguage(catalog, "sensor_hl", "Translated rear left accelerometer with a long title");
            SetLanguage(catalog, "sensor_hr", "Translated rear right accelerometer with a long title");
            int online = 0;
            var language = new Language(root);
            try {
                using (var form = new MainForm(new Settings(root), language, port => new FakeEsp(), () => new ComRecordingState(), () => Volatile.Read(ref online) == 1 ? Targets() : null)) {
                    Exception failure = null;
                    form.StartPosition = FormStartPosition.Manual; form.Location = new Point(-30000, -30000); form.Opacity = 0;
                    form.Shown += (s, e) => form.BeginInvoke(new Action(() => {
                        try {
                            var mode = Descendants(form).OfType<CheckBox>().Single(c => c.Name == "positionMode");
                            foreach (string axisKey in new[] { "axis_x", "axis_y", "axis_z" })
                                Check(Descendants(form).Single(c => c.Name == "show_" + axisKey).Text == language.T(axisKey), "XYZ visibility checkbox reads edited language value");
                            Check(mode.Text == language.T("positions"), "Position mode reads edited language value");
                            var fileMenu = form.MainMenuStrip.Items.Cast<ToolStripMenuItem>().Single(c => c.Name == "fileMenu");
                            Check(fileMenu.Text == language.T("menu_file") && fileMenu.DropDownItems.Cast<ToolStripMenuItem>().Single(c => c.Name == "settingsMenu").Text == language.T("menu_settings"), "New menu path reads edited language values");
                            Check(!mode.Visible, "Position mode stays hidden without COM telemetry");
                            Interlocked.Exchange(ref online, 1);
                            Wait(() => { Application.DoEvents(); return mode.Visible; }); mode.Checked = true;
                            var charts = Descendants(form).OfType<Chart>().ToArray();
                            Wait(() => { Application.DoEvents(); return charts[0].Series["position_4"].Points.Count >= 3; });
                            Check(charts.All(c => c.ChartAreas[0].AxisY2.Minimum == -110 && c.ChartAreas[0].AxisY2.Maximum == 110 && c.ChartAreas[0].AxisY2.Title == language.T("position_unit_symbol")), "Position overlays have fixed secondary +-110 mm axes");
                            Check(charts[0].Series["position_4"].Points.All(p => p.YValues[0] == 41), "Selected position axis renders actual COM targets");
                            Check(Descendants(form).OfType<RadioButton>().Single(c => c.Name == "accelerationMode").Checked, "Position checkbox preserves the selected data mode");
                            Check(charts.All(c => c.Series["axis_x"].Enabled && c.Series["axis_y"].Enabled && c.Series["axis_z"].Enabled), "Overlay keeps XYZ series enabled");
                            Check(charts.All(c => c.Series.Where(series => series.Name.StartsWith("position_")).All(series => series.YAxisType == AxisType.Secondary)), "Position curves use a separate millimetre scale");
                            mode.Checked = false;
                            Check(charts.All(c => c.ChartAreas[0].AxisY2.Enabled == AxisEnabled.False), "Unchecking positions hides their secondary scale");
                            mode.Checked = true;
                            long plotUtc = ClockSync.UtcUs;
                            var acceleration = Enumerable.Range(0, 40).Select(i => {
                                Sample sample = MakeSample(i % 4, (uint)i, (ulong)(1000000 + (i / 4) * 100000), (float)Math.Sin(i));
                                sample.UtcUs = plotUtc - 900000 + (i / 4) * 100000;
                                return sample;
                            }).ToArray();
                            form.ShowSamples(acceleration);
                            Check(charts.All(c => c.Series["axis_x"].Points.Count > 0 && c.Series.Any(series => series.Name.StartsWith("position_") && series.Enabled && series.Points.Count > 0)), "COM positions and acceleration points coexist in all four current charts");
                            Check(Descendants(form).OfType<CheckBox>().Where(c => c.Name.StartsWith("show_axis_") || c.Name == "useFilteredValues").All(c => c.Enabled), "Overlay preserves acceleration channel and filtering controls");
                            form.MainMenuStrip.Items.Cast<ToolStripMenuItem>().Single(c => c.Name == "fileMenu").DropDownItems.Cast<ToolStripMenuItem>().Single(c => c.Name == "settingsMenu").PerformClick();
                            var dialog = form.OwnedForms.Single(c => c.Name == "accelerometerSettings");
                            Check(dialog.Text == language.T("menu_settings") && Descendants(dialog).Single(c => c.Name == "assignmentHint").Text == language.T("position_assignment"), "Settings window and assignment instructions read edited language values");
                            Check(Descendants(dialog).Single(c => c.Name == "maxCaption").Text == language.T("max") && Descendants(dialog).Single(c => c.Name == "maxmaxCaption").Text == language.T("maxmax"), "Moved warning fields read edited language values");
                            for (int sensor = 0; sensor < 4; sensor++) {
                                Check(Descendants(dialog).Single(c => c.Name == "chartAxes" + sensor).Text == language.F("chart_group", "number", Array.IndexOf(new[] { 0, 1, 3, 2 }, sensor) + 1), "Assignment group uses localized visual chart number");
                                for (int axis = 1; axis <= 7; axis++)
                                    Check(Descendants(dialog).Single(c => c.Name == "chart" + sensor + "Axis" + axis).Text == language.AxisName(axis), "Assignment radio button uses localized axis format");
                            }
                            foreach (Size size in new[] { new Size(800, 600), dialog.MinimumSize }) {
                                dialog.Size = size; dialog.PerformLayout(); Application.DoEvents();
                                var scroller = Descendants(dialog).OfType<Panel>().Single(c => c.Name == "settingsScroll");
                                scroller.AutoScrollPosition = Point.Empty; Application.DoEvents();
                                foreach (var box in Descendants(dialog).OfType<RadioButton>()) {
                                    Check(box.Width >= box.PreferredSize.Width && box.Right <= box.Parent.ClientSize.Width && box.Bottom <= box.Parent.ClientSize.Height, "Long translated axis labels fit the settings flow layout: " + box.Name + " " + box.Bounds + " within " + box.Parent.ClientSize + " preferred " + box.Parent.GetPreferredSize(new Size(box.Parent.Width, 0)) + " group minimum " + box.Parent.Parent.MinimumSize + " group actual " + box.Parent.Parent.ClientSize + " display " + box.Parent.Parent.DisplayRectangle);
                                }
                                using (var bitmap = new Bitmap(dialog.Width, dialog.Height)) {
                                    dialog.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                                    string directory = Path.Combine(root, "screenshots"); Directory.CreateDirectory(directory);
                                    bitmap.Save(Path.Combine(directory, "accelerometer-settings-" + size.Width + ".png"));
                                }
                                for (int sensor = 0; sensor < 4; sensor++) {
                                    Control group = Descendants(dialog).Single(c => c.Name == "chartAxes" + sensor);
                                    scroller.ScrollControlIntoView(group); Application.DoEvents();
                                    Control lastAxis = Descendants(group).Single(c => c.Name == "chart" + sensor + "Axis7");
                                    Point bottom = scroller.PointToClient(lastAxis.PointToScreen(new Point(lastAxis.Width, lastAxis.Height)));
                                    Check(bottom.Y <= scroller.ClientSize.Height && bottom.X <= scroller.ClientSize.Width, "Each settings group can scroll its final axis into view: " + group.Name + " " + bottom + " within " + scroller.ClientSize + " scroll " + scroller.AutoScrollPosition + " min " + scroller.AutoScrollMinSize + " max " + scroller.VerticalScroll.Maximum + " content " + scroller.Controls[0].Bounds + " group " + group.Bounds);
                                }
                                using (var bitmap = new Bitmap(dialog.Width, dialog.Height)) {
                                    dialog.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                                    bitmap.Save(Path.Combine(root, "screenshots", "accelerometer-settings-bottom-" + size.Width + ".png"));
                                }
                            }
                            foreach (int axis in new[] { 1, 2, 3, 4, 5, 6, 7 }) {
                                Descendants(dialog).OfType<RadioButton>().Single(c => c.Name == "chart0Axis" + axis).Checked = true;
                                Check(new Settings(root).ChartAxes[0] == axis && new Settings(root).ChartAxes.Distinct().Count() == 4, "Each axis selection persists a unique 1:1 mapping");
                                Check(charts.All(c => c.Series.Count(series => series.Name.StartsWith("position_") && series.Enabled) == 1), "Every position chart enables exactly one COM axis");
                                Check(charts[0].Series["position_" + axis].Enabled, "Chart displays its selected COM axis");
                                Check(charts[0].Titles["sensorTitle"].Text == language.F("sensor_chart_title", "sensor", language.AxisName(axis), "unit", language.T("acceleration_unit")), "Chart title follows the selected radio name immediately");
                                for (int sensor = 0; sensor < 4; sensor++)
                                    Check(Descendants(dialog).OfType<RadioButton>().Count(c => c.Name.StartsWith("chart" + sensor + "Axis") && c.Checked) == 1, "Each settings group retains exactly one selected axis");
                            }
                            var beforeSwap = new Settings(root).ChartAxes;
                            Descendants(dialog).OfType<RadioButton>().Single(c => c.Name == "chart0Axis" + beforeSwap[1]).Checked = true;
                            var swapped = new Settings(root).ChartAxes;
                            Check(swapped[0] == beforeSwap[1] && swapped[1] == beforeSwap[0], "Selecting an assigned axis swaps the two charts");
                            string[] modeNames = { "accelerationMode", "angleMode" };
                            string[] modeUnits = { "acceleration_unit", "angle_unit" };
                            for (int view = 0; view < modeNames.Length; view++) {
                                Descendants(form).OfType<RadioButton>().Single(c => c.Name == modeNames[view]).PerformClick();
                                for (int sensor = 0; sensor < 4; sensor++)
                                    Check(charts[sensor].Titles["sensorTitle"].Text == language.F("sensor_chart_title", "sensor", language.AxisName(swapped[sensor]), "unit", language.T(modeUnits[view])), "Chart title follows its selected name in every display mode");
                            }
                            Check(charts[0].Series.Where(c => c.Name.StartsWith("position_")).Select((series, axis) => series.LegendText == language.AxisName(axis + 1)).All(value => value), "All seven position legends read the localized format");
                            Check(charts[0].Titles["sensorTitle"].Text == language.F("sensor_chart_title", "sensor", language.AxisName(new Settings(root).ChartAxes[0]), "unit", language.T("angle_unit")), "Overlay retains localized angle header");
                            foreach (Size size in new[] { new Size(1360, 960), form.MinimumSize }) {
                                form.Size = size; form.PerformLayout(); Application.DoEvents();
                                foreach (Sample sample in acceleration) sample.UtcUs += ClockSync.UtcUs - plotUtc;
                                plotUtc = ClockSync.UtcUs;
                                form.ShowSamples(acceleration);
                                using (var bitmap = new Bitmap(form.Width, form.Height)) {
                                    form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                                    string directory = Path.Combine(root, "screenshots"); Directory.CreateDirectory(directory);
                                    bitmap.Save(Path.Combine(directory, "accelerometer-positions-" + size.Width + ".png"));
                                }
                            }
                            dialog.Close(); Check(!dialog.IsDisposed && !dialog.Visible, "Settings dialog closes independently and can be reopened");
                            Interlocked.Exchange(ref online, 0);
                            Wait(() => { Application.DoEvents(); return !mode.Visible; });
                            Check(!mode.Checked && Descendants(form).OfType<RadioButton>().Single(c => c.Name == "angleMode").Checked, "COM loss removes the overlay and preserves angle mode");
                            Check(charts.All(c => c.ChartAreas[0].AxisY2.Enabled == AxisEnabled.False && !c.Series.Any(series => series.Name.StartsWith("position_") && series.Enabled)), "COM loss clears positions and hides their scale");
                            Descendants(form).OfType<RadioButton>().Single(c => c.Name == "accelerationMode").PerformClick();
                            var showX = Descendants(form).OfType<CheckBox>().Single(c => c.Name == "show_axis_x"); showX.Checked = false;
                            form.ShowSamples(Enumerable.Range(0, 500).Select(i => MakeSample(i % 4, (uint)i, (ulong)(i * 10000 + 1), i)).ToArray());
                            Check(charts.All(c => !c.Series["axis_x"].Enabled && c.Series["axis_y"].Enabled && c.Series["axis_z"].Enabled), "XYZ checkboxes independently hide acceleration channels");
                            Descendants(form).OfType<RadioButton>().Single(c => c.Name == "angleMode").PerformClick();
                            Check(charts.All(c => !c.Series["axis_x"].Enabled), "XYZ visibility persists in angle mode");
                            showX.Checked = true;
                        }
                        catch (Exception error) { failure = error; }
                        finally { form.Close(); }
                    }));
                    Application.Run(form); if (failure != null) throw failure;
                }
            }
            finally { File.WriteAllText(ini, original); File.WriteAllText(catalog, originalCatalog); }
        }
    }
}
