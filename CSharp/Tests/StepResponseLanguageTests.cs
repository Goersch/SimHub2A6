using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Windows.Forms.DataVisualization.Charting;
using SimHub2SimRig.Com;
using SimHub2SimRig.HMI;
using SimHub2SimRig.Shared;

namespace SimHub2SimRig.Tests
{
    public static partial class TestProgram
    {
        static void StepResponseLanguage()
        {
            // These native tests pump DoEvents without Application.Run. Keep
            // async file-list continuations on the same STA as the controls.
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            string isolated = Prepare(root), path = Path.Combine(isolated, "INI", "Language.ini");
            string text = File.ReadAllText(path);
            Action<string, string, string> change = (section, key, value) => {
                string pattern = @"(?ms)(^\[" + Regex.Escape(section) + @"\]\r?\n)(.*?)(?=^\[|\z)";
                text = Regex.Replace(text, pattern, match => match.Groups[1].Value + Regex.Replace(match.Groups[2].Value, @"(?m)^" + Regex.Escape(key) + @"\s*=.*$", key + " = " + value));
            };
            const string title = "Parametrierte Sprungantworten mit Positionsmessung";
            const string groupTitle = "Gemeinsam zu bewegende Achsengruppen";
            const string chartAxesTitle = "Einzeln ein- oder auszublendende Diagrammachsen";
            const string heightText = "Gesamte Sprunghoehe in Millimetern";
            const string pauseText = "Wartezeit zwischen den Fahrten in Sekunden";
            const string startText = "Sprungantwort aufnehmen";
            change("StepResponse", "title", title);
            change("StepResponse", "axes", groupTitle);
            change("StepResponse", "chart_axes", chartAxesTitle);
            change("StepResponse", "height_mm", heightText);
            change("StepResponse", "pause_seconds", pauseText);
            change("StepResponse", "start", startText);
            change("Analysis", "signal_target", "Gemeinsame Sollposition aus Sprachdatei");
            change("Analysis", "no_data", "Keine Messdaten aus Sprachdatei");
            change("Analysis", "loading_data", "Neue Vorschau wird aus Sprachdatei geladen");
            change("Analysis", "preview_status", "AusDatei {file} wurden {points} Werte geladen");
            for (int group = 1; group <= 4; group++) change("StepResponse", "group_" + group, "Laengere Achsengruppenbezeichnung " + group);
            for (int axis = 1; axis <= 7; axis++) change("Analysis", "axis_" + axis, "Diagrammachse " + axis + " mit laengerer Beschriftung");
            change("MessageTexts", "step_response_preparation", "Sprungantwort vorbereiten aus Sprachdatei");
            change("MessageTexts", "step_response_run", "Sprungantwort messen aus Sprachdatei");
            change("MessageTexts", "step_response_finish", "Sprungantwort abschliessen aus Sprachdatei");
            change("MessageTexts", "step_response_required", "Zuerst den ruhenden Sprungantwortdialog oeffnen");
            change("MessageTexts", "step_response_input", "Ungueltige Sprunghoehe oder Pausenzeit");
            change("MessageTexts", "step_response_travel", "Sprungantwort ausserhalb des Achswegs");
            change("MessageTexts", "step_response_acquisition", "Positionsmessung fehlgeschlagen: {error}");
            File.WriteAllText(path, text);
            var ui = new UiContext(isolated, "SimHub2SimRig.StepResponseLanguage." + Guid.NewGuid().ToString("N"));
            Equal("Stroke (mm)", new Ini(Path.Combine(root, "INI", "Language.ini")).Get("StepResponse", "height_mm"), "Default step height label is displayed in English");
            Equal("Sprungantwort vorbereiten aus Sprachdatei", ui.Message("Step response preparation"), "Preparation activity uses its configured presentation");
            Equal("Sprungantwort messen aus Sprachdatei", ui.Message("Step response"), "Acquisition activity uses its configured presentation");
            Equal("Sprungantwort abschliessen aus Sprachdatei", ui.Message("Finish step response"), "Closing activity uses its configured presentation");
            Equal("Zuerst den ruhenden Sprungantwortdialog oeffnen", ui.Message("Open idle step response first"), "Step-dialog interlock is configurable");
            Equal("Ungueltige Sprunghoehe oder Pausenzeit", ui.Message("Invalid step response height or pause"), "Step input validation is configurable");
            Equal("Sprungantwort ausserhalb des Achswegs", ui.Message("Step response exceeds axis travel"), "Travel validation is configurable");
            Equal("Positionsmessung fehlgeschlagen: External device detail 42", ui.Message("Step response acquisition failed: External device detail 42"), "Acquisition context is translated while external details are preserved");
            Check(ui.Message("Step response stopped").Contains("Sprungantwort messen aus Sprachdatei"), "Stopped-job presentation recursively translates the new activity");

            Status status;
            using (var engine = new Engine(new Configuration(isolated), true)) status = engine.Snapshot();
            status.Initialized = true; status.StepResponse = true; status.Playback = "stopped"; status.Mode = "simhub";
            ui.Status = status;
            string screenshots = Path.Combine(root, "CSharp", "Tests", "screenshots");
            Directory.CreateDirectory(screenshots);
            using (var main = new MainForm(ui))
            using (var form = new AnalysisForm(ui, true))
            {
                ((System.Windows.Forms.Timer)typeof(MainForm).GetField("refresh", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(main)).Stop();
                ((System.Windows.Forms.Timer)typeof(MainForm).GetField("clockRefresh", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(main)).Stop();
                main.UpdateStatus(status);
                var tools = main.MainMenuStrip.Items.OfType<ToolStripMenuItem>().Single(item => item.Name == "toolsMenu");
                var menuItem = tools.DropDownItems.OfType<ToolStripMenuItem>().Single(item => item.Name == "stepResponseMenu");
                Equal(title, menuItem.Text, "Tools menu uses the edited step-response title");
                Equal(title, form.Text, "Dialog title uses the edited language file");
                Equal(groupTitle, Descendants(form).OfType<GroupBox>().Single(group => group.Name == "stepAxisGroups").Text, "Axis group caption is configurable");
                Equal(chartAxesTitle, Descendants(form).Single(control => control.Name == "stepChartAxesLabel").Text, "Chart axis visibility caption uses the edited language file");
                for (int axis = 1; axis <= 7; axis++)
                    Equal("Diagrammachse " + axis + " mit laengerer Beschriftung", Descendants(form).OfType<CheckBox>().Single(box => box.Name == "stepChartAxis" + axis).Text, "Individual chart-axis captions use the existing localized axis names");
                Equal(heightText, Descendants(form).Single(control => control.Name == "stepHeightLabel").Text, "Step-height label is configurable");
                Equal(pauseText, Descendants(form).Single(control => control.Name == "stepPauseLabel").Text, "Pause label is configurable");
                var start = Descendants(form).OfType<Button>().Single(button => button.Name == "stepStart");
                Equal(startText, start.Text, "Start button is configurable");
                for (int group = 0; group < 4; group++)
                    Equal("Laengere Achsengruppenbezeichnung " + (group + 1), Descendants(form).OfType<RadioButton>().Single(box => box.Name == "stepGroup" + group).Text, "Each axis-group caption is configurable");
                var height = Descendants(form).OfType<NumericUpDown>().Single(input => input.Name == "stepHeight");
                var pause = Descendants(form).OfType<NumericUpDown>().Single(input => input.Name == "stepPause");
                Equal(10M, height.Minimum, "Localized dialog preserves minimum height"); Equal(200M, height.Maximum, "Localized dialog preserves maximum height");
                Equal(1M, pause.Minimum, "Localized dialog preserves minimum pause"); Equal(10M, pause.Maximum, "Localized dialog preserves maximum pause");
                form.SetPreview(new[] {
                    new Sample { Seconds = 0, Target = new double[7], Calculated = new double[7], Actual = new double[7], Ground = new double[7] },
                    new Sample { Seconds = 1, Target = Enumerable.Repeat(10.0, 7).ToArray(), Calculated = new double[7], Actual = new double[7], Ground = new double[7] }
                });
                form.UpdateStatus(status);
                Check(start.Enabled, "Localized ready dialog allows starting a selected group");
                status.Busy = true; form.UpdateStatus(status);
                Check(!start.Enabled && !height.Enabled && !pause.Enabled, "Busy status preserves the input and start interlock with localized captions");
                status.Busy = false; form.UpdateStatus(status);
                var hub = Descendants(form).OfType<RadioButton>().Single(box => box.Name == "stepGroup3");
                hub.Checked = true;
                var chart = Descendants(form).OfType<Chart>().Single();
                Equal(5, chart.Series.Count, "Localized hub selection shows one common target and four actual curves");
                Equal("Gemeinsame Sollposition aus Sprachdatei", chart.Series["stepTarget"].LegendText, "Common target legend uses the configured target label");
                Equal(1, Descendants(form).OfType<RadioButton>().Count(button => button.Checked), "Only one localized movement group is selected");
                var front = Descendants(form).OfType<RadioButton>().Single(button => button.Name == "stepGroup0");
                front.Checked = true;
                Check(!hub.Checked && chart.Series.Count == 2, "Selecting a single-axis radio button deselects the hub group");
                hub.Checked = true;
                Check(chart.Series.Cast<Series>().All(series => series.Name == "stepTarget" || series.Name.EndsWith("signal2")), "Localized step response retains only target and actual signal series");
                var axis4 = Descendants(form).OfType<CheckBox>().Single(box => box.Name == "stepChartAxis4");
                axis4.Checked = false;
                Equal(4, chart.Series.Count, "A localized chart-axis control hides only its actual signal");
                Check(chart.Series.IndexOf("stepTarget") >= 0, "Common target remains visible when one actual curve is hidden");
                Check(hub.Checked, "Hiding a localized hub curve preserves the shared movement group");
                axis4.Checked = true;
                Equal(5, chart.Series.Count, "The localized hub curve can be restored independently");
                var hubCurves = Descendants(form).OfType<CheckBox>().Where(box => new[] { "stepChartAxis4", "stepChartAxis5", "stepChartAxis6", "stepChartAxis7" }.Contains(box.Name)).ToArray();
                foreach (var curve in hubCurves) curve.Checked = false;
                Equal(1, chart.Series.Count, "Common target remains as a single curve when all actual curves are hidden");
                foreach (var curve in hubCurves) curve.Checked = true;

                form.StartPosition = FormStartPosition.Manual; form.Location = new Point(-30000, -30000); form.Opacity = 0;
                form.Show(); Application.DoEvents();
                Size normal = form.Size;
                foreach (bool minimum in new[] { false, true, false })
                {
                    form.Size = minimum ? form.MinimumSize : normal;
                    form.PerformLayout(); Application.DoEvents();
                    var header = Descendants(form).OfType<GroupBox>().Single(group => group.Name == "stepAxisGroups");
                    Check(header.Height < 100, "Movement radio header uses its content height instead of the previous fixed 100-pixel row");
                    Check(chart.Top - header.Bottom <= 10, "Chart follows the compact movement header without a blank row");
                    Check(chart.Height >= chart.MinimumSize.Height && chart.Width >= chart.MinimumSize.Width, "Wrapped localized selectors preserve the chart's configured minimum size");
                    foreach (Control control in Descendants(form).Where(control => control is Label || control is CheckBox || control is RadioButton || control is NumericUpDown || control is Button))
                    {
                        if (!control.Visible || control.Name == "analysisStatus") continue;
                        Rectangle bounds = control.RectangleToScreen(control.ClientRectangle);
                        for (Control parent = control.Parent; parent != null && parent != form; parent = parent.Parent)
                            Check(parent.ClientRectangle.Contains(parent.RectangleToClient(bounds)), "Long step-response control remains inside its ancestors at minimum=" + minimum + ": " + control.Name);
                        if (control is Button || control is CheckBox || control is RadioButton || control is Label)
                            Check(control.ClientSize.Width >= TextRenderer.MeasureText(control.Text, control.Font).Width, "Localized step-response caption has enough width at minimum=" + minimum + ": " + control.Name);
                    }
                    using (var bitmap = new Bitmap(form.Width, form.Height))
                    {
                        form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                        bitmap.Save(Path.Combine(screenshots, minimum ? "step-response-language-minimum.png" : "step-response-language.png"));
                    }
                }
                status.Activity = "Step response"; status.LastError = "Step response acquisition failed: External device detail 42";
                status.Messages = new string[0]; main.UpdateStatus(status);
                var log = Descendants(main).OfType<LogTable>().Single(table => table.Name == "statusHistory");
                Check(log.Rows.Cast<DataGridViewRow>().Any(row => Convert.ToString(row.Cells["message"].Value).Contains("Sprungantwort messen aus Sprachdatei")), "Dynamic main activity uses the configured step-response translation");
                Check(log.Rows.Cast<DataGridViewRow>().Any(row => Convert.ToString(row.Cells["message"].Value).Contains("Positionsmessung fehlgeschlagen: External device detail 42")), "Dynamic main error preserves the configured acquisition context");
                form.ForceClose();
            }
            StepResponseAutoloadLanguage(isolated);
        }

        static void StepResponseAutoloadLanguage(string isolated)
        {
            string pipe = "SimHub2SimRig.AutoloadLanguage." + Guid.NewGuid().ToString("N");
            var engine = new Engine(new Configuration(isolated), true);
            var initialized = typeof(Engine).GetField("initialized", BindingFlags.Instance | BindingFlags.NonPublic);
            try
            {
                // Only read-only file and preview IPC is exercised; no bus is opened.
                initialized.SetValue(engine, true);
                using (var server = new PipeServer(engine, pipe))
                {
                    server.Start();
                    var ui = new UiContext(isolated, pipe);
                    Status state = engine.Snapshot(); state.StepResponse = true; ui.Status = state;
                    using (var form = new AnalysisForm(ui, true))
                    {
                        form.StartPosition = FormStartPosition.Manual; form.Location = new Point(-30000, -30000); form.Opacity = 0;
                        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                        form.Show();
                        var status = Descendants(form).OfType<Label>().Single(label => label.Name == "analysisStatus");
                        var files = Descendants(form).OfType<ListBox>().Single(list => list.Name == "analysisFiles");
                        var chart = Descendants(form).OfType<Chart>().Single();
                        UiUntil(() => status.Text == "Keine Messdaten aus Sprachdatei", "Empty file refresh displays the configured no-data text");
                        Equal("Keine Messdaten aus Sprachdatei", chart.Titles[0].Text, "Empty chart title shares the configured no-data presentation");

                        string name = "SA_language_autoload.csv";
                        string header = "Timestamp;" + string.Join(";", new[] { "TargetPosition", "CalculatedActualPosition", "ActualPosition" }.SelectMany(prefix => Enumerable.Range(1, 7).Select(axis => prefix + axis)));
                        string zeros = string.Join(";", Enumerable.Repeat("0", 21));
                        string values = string.Join(";", Enumerable.Repeat("10", 7).Concat(Enumerable.Repeat("8", 7)).Concat(Enumerable.Repeat("9", 7)));
                        File.WriteAllText(engine.Config.PathFor("LOG/SimHubData/" + name), header + "\n2026-01-01 10:00:00.000;" + zeros + "\n2026-01-01 10:00:01.000;" + values + "\n");
                        var seen = new System.Collections.Generic.List<string>();
                        status.TextChanged += (sender, args) => seen.Add(status.Text);
                        state.StepResponseFile = name;
                        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                        form.UpdateStatus(state);
                        UiUntil(() => files.Enabled && status.Text == "AusDatei " + name + " wurden 2 Werte geladen", "Automatic preview uses translated filename and sample-count presentation");
                        Check(seen.Contains("Neue Vorschau wird aus Sprachdatei geladen"), "Automatic preview passes through the configured loading text");
                        Equal(name, (string)files.SelectedItem, "Translated completion status retains the technical CSV filename");
                        Near(10, chart.Series["stepTarget"].Points.Last().YValues[0], "Localized automatic preview draws its target values");
                        Near(9, chart.Series["axis0signal2"].Points.Last().YValues[0], "Localized automatic preview draws its actual feedback values");
                        form.ForceClose();
                    }
                }
            }
            finally { initialized.SetValue(engine, false); engine.Dispose(); }
        }
    }
}
