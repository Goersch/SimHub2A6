using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using System.Windows.Forms.DataVisualization.Charting;
using SimHub2SimRig.Shared;

namespace SimHub2SimRig.HMI
{
    public sealed class AnalysisForm : Form
    {
        readonly UiContext ui;
        readonly ListBox files = new ListBox { Name = "analysisFiles" };
        readonly CheckBox[] axes = new CheckBox[7], signals = new CheckBox[4];
        readonly Chart chart;
        readonly Button play, pause, stop;
        readonly bool stepResponse;
        readonly RadioButton[] groups = new RadioButton[4];
        readonly CheckBox[] chartAxes = new CheckBox[7];
        readonly FlowLayoutPanel chartAxesFlow;
        readonly NumericUpDown height = new NumericUpDown { Name = "stepHeight", Minimum = 10, Maximum = 200, Value = 20, Width = 75 };
        readonly NumericUpDown pauseSeconds = new NumericUpDown { Name = "stepPause", Minimum = 1, Maximum = 10, Value = 2, Width = 65 };
        Button start;
        bool commandPending, replacingFiles, refreshingStepResponse, shown;
        string loadedStepResponseFile, pendingStepResponseFile;
        Status stepStatus;
        readonly Button[] seek = new Button[4];
        readonly Label status = new Label { Name = "analysisStatus" };
        readonly Color[] colors = { Color.FromArgb(214, 39, 40), Color.FromArgb(255, 127, 14), Color.FromArgb(44, 160, 44), Color.FromArgb(31, 119, 180), Color.FromArgb(148, 103, 189), Color.FromArgb(140, 86, 75), Color.FromArgb(23, 190, 207) };
        Sample[] samples = new Sample[0];
        int generation, filesGeneration;
        bool force, closing;
        public AnalysisForm(UiContext ui, bool stepResponse = false)
        {
            Icon = AppIcon.Value;
            this.ui = ui; this.stepResponse = stepResponse; Name = stepResponse ? "stepResponseForm" : "analysisForm"; Text = stepResponse ? ui.T("StepResponse", "title") : ui.T("Analysis", "title"); Font = new Font("Segoe UI", 9); Size = new Size(1350, 780); MinimumSize = new Size(1000, 600); StartPosition = FormStartPosition.CenterParent;
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 5, Padding = new Padding(16) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 235)); layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 100)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 65)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30)); Controls.Add(layout);
            files.Dock = DockStyle.Fill; files.SelectedIndexChanged += async (s, e) => { if (!replacingFiles) await LoadPreview(); }; layout.Controls.Add(files, 0, 0); layout.SetRowSpan(files, 5);
            var selectors = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true };
            selectors.Controls.Add(UiContext.Button(ui.T("Analysis", "deselect_all_axes"), () => { foreach (var a in axes) a.Checked = false; }));
            selectors.Controls.Add(UiContext.Button(ui.T("Analysis", "select_hub_axes"), () => { for (int i = 0; i < 7; i++) axes[i].Checked = i >= 3; }));
            for (int i = 0; i < 7; i++) { axes[i] = new CheckBox { Text = ui.T("Analysis", "axis_" + (i + 1)), Checked = true, AutoSize = true, ForeColor = colors[i] }; axes[i].CheckedChanged += (s, e) => Draw(); selectors.Controls.Add(axes[i]); }
            if (stepResponse)
            {
                var groupBox = new GroupBox { Name = "stepAxisGroups", Text = ui.T("StepResponse", "axes"), Dock = DockStyle.Fill };
                var groupFlow = new FlowLayoutPanel { Dock = DockStyle.Fill };
                groupBox.Controls.Add(groupFlow);
                for (int i = 0; i < groups.Length; i++)
                {
                    int group = i;
                    groups[i] = new RadioButton { Name = "stepGroup" + i, Text = ui.T("StepResponse", "group_" + (i + 1)), AutoSize = true, Checked = i == 0 };
                    groups[i].CheckedChanged += (sender, args) => {
                        if (!groups[group].Checked) return;
                        for (int a = 0; a < axes.Length; a++) axes[a].Checked = group < 3 ? a == group : a >= 3;
                        UpdateChartAxes();
                        if (ui.Status != null) UpdateStatus(ui.Status);
                    };
                    groupFlow.Controls.Add(groups[i]);
                }
                for (int a = 0; a < 7; a++) axes[a].Checked = a == 0;
                // Size the wrapped radio row from its available width. Nested
                // AutoSize containers otherwise retain the one-line height
                // when narrowing the form and can clip the last radio button.
                bool fittingGroups = false;
                Action fitGroups = () => {
                    if (fittingGroups) return;
                    fittingGroups = true;
                    try
                    {
                        int height = groupFlow.GetPreferredSize(new Size(Math.Max(1, groupBox.DisplayRectangle.Width), 0)).Height;
                        height += groupBox.Height - groupBox.DisplayRectangle.Height + groupBox.Margin.Vertical;
                        if (Math.Abs(layout.RowStyles[0].Height - height) > .5) layout.RowStyles[0].Height = height;
                    }
                    finally { fittingGroups = false; }
                };
                bool groupFitQueued = false;
                Action queueGroupFit = () => {
                    if (groupBox.IsDisposed || groupBox.Disposing) return;
                    if (!groupBox.IsHandleCreated) { fitGroups(); return; }
                    if (groupFitQueued) return;
                    groupFitQueued = true;
                    groupBox.BeginInvoke(new Action(() => {
                        groupFitQueued = false;
                        if (!groupBox.IsDisposed) fitGroups();
                    }));
                };
                groupBox.SizeChanged += (s, e) => queueGroupFit();
                groupFlow.Layout += (s, e) => queueGroupFit();
                layout.Controls.Add(groupBox, 1, 0);
                fitGroups();
            }
            else layout.Controls.Add(selectors, 1, 0);
            chart = UiContext.Chart(ui.T("Analysis", "time_axis_seconds"), ui.T("Common", "unit_mm"), ui); layout.Controls.Add(chart, 1, 1);
            var signalFlow = new FlowLayoutPanel { Dock = DockStyle.Fill };
            string[] keys = { "signal_target", "signal_calculated_actual", "signal_actual", "signal_ground_deviation" };
            for (int i = 0; i < 4; i++)
            {
                signals[i] = new CheckBox { Name = "analysisSignal" + i, Text = ui.T("Analysis", keys[i]), Checked = i == 0 || (stepResponse && i == 2), AutoSize = true };
                signals[i].CheckedChanged += (s, e) => Draw();
                if (!stepResponse || i == 0 || i == 2) signalFlow.Controls.Add(signals[i]);
            }
            if (stepResponse)
            {
                signalFlow.Name = "stepChartAxes";
                signalFlow.AutoSize = true;
                signalFlow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                signalFlow.SetFlowBreak(signals[2], true);
                chartAxesFlow = signalFlow;
                chartAxesFlow.Controls.Add(new Label { Name = "stepChartAxesLabel", Text = ui.T("StepResponse", "chart_axes"), AutoSize = true, Margin = new Padding(3, 5, 6, 0) });
                for (int i = 0; i < chartAxes.Length; i++)
                {
                    chartAxes[i] = new CheckBox { Name = "stepChartAxis" + (i + 1), Text = ui.T("Analysis", "axis_" + (i + 1)), Checked = true, AutoSize = true, ForeColor = colors[i] };
                    chartAxes[i].CheckedChanged += (s, e) => Draw();
                    chartAxesFlow.Controls.Add(chartAxes[i]);
                }
                layout.RowStyles[2].SizeType = SizeType.AutoSize;
                layout.Controls.Add(signalFlow, 1, 2);
                UpdateChartAxes();
            }
            else layout.Controls.Add(signalFlow, 1, 2);
            // Let wrapped playback controls take height from the chart at narrow widths.
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            play = UiContext.Button(ui.T("Analysis", "play"), async () => {
                if (files.SelectedItem == null) return;
                await ui.Command(this, new Request { Operation = "playback.play", FileName = (string)files.SelectedItem, Axes = Enumerable.Range(1, 7).Where(a => axes[a - 1].Checked).ToArray() });
            });
            pause = UiContext.Button(ui.T("Analysis", "pause"), async () => await ui.Command(this, new Request { Operation = "playback.pause" }));
            stop = UiContext.Button(ui.T("Analysis", "stop"), async () => await ui.Command(this, new Request { Operation = "playback.stop" }));
            buttons.Controls.AddRange(new Control[] { play, pause, stop });
            int[] deltas = { -60, -10, 10, 60 };
            for (int i = 0; i < 4; i++) { int delta = deltas[i]; seek[i] = UiContext.Button(ui.F("Analysis", "seek", "seconds", delta), async () => await ui.Command(this, new Request { Operation = "playback.seek", Seconds = delta })); seek[i].MinimumSize = new Size(60, 32); seek[i].Width = 60; buttons.Controls.Add(seek[i]); }
            if (stepResponse)
            {
                buttons.Controls.Clear();
                buttons.Controls.Add(new Label { Name = "stepHeightLabel", Text = ui.T("StepResponse", "height_mm"), AutoSize = true, Margin = new Padding(4, 10, 4, 0) });
                buttons.Controls.Add(height);
                buttons.Controls.Add(new Label { Name = "stepPauseLabel", Text = ui.T("StepResponse", "pause_seconds"), AutoSize = true, Margin = new Padding(4, 10, 4, 0) });
                buttons.Controls.Add(pauseSeconds);
                start = UiContext.Button(ui.T("StepResponse", "start"), async () => {
                    if (commandPending) return;
                    commandPending = true; start.Enabled = false;
                    bool accepted = await ui.Command(this, new Request { Operation = "stepresponse.start", HeightMm = (double)height.Value, Seconds = (double)pauseSeconds.Value, Axes = Enumerable.Range(1, 7).Where(a => axes[a - 1].Checked).ToArray() });
                    if (IsDisposed) return;
                    commandPending = false;
                    if (!accepted && ui.Status != null) UpdateStatus(ui.Status);
                });
                start.Name = "stepStart"; start.Enabled = false;
                buttons.Controls.Add(start);
            }
            layout.Controls.Add(buttons, 1, 3); status.AutoSize = true; layout.Controls.Add(status, 1, 4);
            Shown += async (s, e) => {
                shown = true;
                if (stepResponse && !string.IsNullOrEmpty(pendingStepResponseFile)) RefreshCompletedStepResponse();
                else await RefreshFiles(false);
            };
            FormClosing += async (s, e) => {
                if (force || e.CloseReason == CloseReason.FormOwnerClosing) return; e.Cancel = true; if (closing) return; closing = true;
                if (await ui.Command(this, new Request { Operation = stepResponse ? "stepresponse.close" : "analysis.close" })) { force = true; Close(); }
                closing = false;
            };
            if (ui.Status != null) UpdateStatus(ui.Status);
        }
        async System.Threading.Tasks.Task<bool> RefreshFiles(bool selectNewest, string preferredFile = null)
        {
            int current = ++filesGeneration;
            try
            {
                Reply reply = await ui.Call(new Request { Operation = "files" });
                if (IsDisposed || current != filesGeneration) return false;
                string selected = files.SelectedItem as string;
                bool available = preferredFile == null;
                // Invalidate pending previews, and await exactly one preview for
                // the selected file after replacing the complete file list.
                ++generation;
                replacingFiles = true; files.BeginUpdate();
                try
                {
                    files.Items.Clear();
                    files.Items.AddRange(reply.Files.Where(f => f.StartsWith("SA_", StringComparison.OrdinalIgnoreCase) == stepResponse).ToArray());
                    if (files.Items.Count > 0)
                    {
                        int preferred = preferredFile == null ? -1 : files.Items.IndexOf(preferredFile);
                        available |= preferred >= 0;
                        int active = preferred >= 0 ? preferred : selectNewest ? -1 : files.Items.IndexOf(selected ?? (ui.Status == null ? "" : ui.Status.PlaybackFile ?? ""));
                        files.SelectedIndex = active < 0 ? 0 : active;
                    }
                }
                finally { files.EndUpdate(); replacingFiles = false; }
                if (files.Items.Count == 0) { SetPreview(new Sample[0]); status.Text = ui.T("Analysis", "no_data"); return false; }
                return available && await LoadPreview();
            }
            catch (Exception failure) { if (!IsDisposed && current == filesGeneration) status.Text = ui.F("Errors", "files_failed", "error", ui.Message(failure.Message)); }
            return false;
        }
        public void ForceClose() { force = true; Close(); }
        async System.Threading.Tasks.Task<bool> LoadPreview()
        {
            if (files.SelectedItem == null) return false; int current = ++generation;
            string file = (string)files.SelectedItem; status.Text = ui.T("Analysis", "loading_data");
            try
            {
                Reply reply = await ui.Call(new Request { Operation = "preview", FileName = file });
                if (IsDisposed || current != generation) return false;
                SetPreview(reply.Samples); status.Text = ui.F("Analysis", "preview_status", "file", file, "points", samples.Length);
                return true;
            }
            catch (Exception e) { if (!IsDisposed && current == generation) status.Text = ui.F("Errors", "preview_failed", "error", ui.Message(e.Message)); }
            return false;
        }
        public void SetPreview(Sample[] values) { samples = values ?? new Sample[0]; Draw(); }
        void UpdateChartAxes()
        {
            if (chartAxesFlow == null) return;
            for (int i = 0; i < chartAxes.Length; i++) chartAxes[i].Visible = axes[i].Checked;
        }
        void Draw()
        {
            if (chart == null || signals.Any(s => s == null)) return;
            chart.Series.Clear(); ChartDashStyle[] styles = { ChartDashStyle.Solid, ChartDashStyle.Dash, ChartDashStyle.Dot, ChartDashStyle.DashDot };
            chart.Titles.Clear(); if (samples.Length == 0) chart.Titles.Add(ui.T("Analysis", "no_data"));
            if (stepResponse) { DrawStepResponse(); return; }
            for (int a = 0; a < 7; a++) if (axes[a].Checked)
                for (int signal = 0; signal < 4; signal++) if (signals[signal].Checked && (signal != 3 || a >= 3))
                {
                    var series = new Series("axis" + a + "signal" + signal) { LegendText = ui.F("Analysis", "series_name", "axis", axes[a].Text, "signal", signals[signal].Text), ChartType = SeriesChartType.FastLine, Color = colors[a], BorderWidth = signal == 2 ? 2 : 1, BorderDashStyle = styles[signal] };
                    foreach (Sample sample in samples) series.Points.AddXY(sample.Seconds, (signal == 0 ? sample.Target : signal == 1 ? sample.Calculated : signal == 2 ? sample.Actual : sample.Ground)[a]);
                    chart.Series.Add(series);
                }
            signals[3].Enabled = axes.Skip(3).Any(a => a.Checked);
        }
        void DrawStepResponse()
        {
            chart.AntiAliasing = AntiAliasingStyles.All;
            int selected = Array.FindIndex(axes, axis => axis.Checked);
            if (selected < 0) return;
            if (signals[0].Checked)
            {
                var target = new Series("stepTarget") { LegendText = signals[0].Text, ChartType = SeriesChartType.Line, Color = Color.Black, BorderWidth = 2, BorderDashStyle = ChartDashStyle.Solid };
                double previousTime = 0, previousValue = 0;
                bool first = true;
                foreach (Sample sample in samples)
                {
                    double time = Math.Max(previousTime, sample.TargetSeconds ?? sample.Seconds);
                    double value = sample.Target[selected];
                    if (first) { target.Points.AddXY(time, value); first = false; previousTime = time; }
                    else if (value != previousValue)
                    {
                        // Hold the old setpoint until the real trigger instant;
                        // both sides of the jump share exactly the same X value.
                        target.Points.AddXY(time, previousValue);
                        target.Points.AddXY(time, value);
                        previousTime = time;
                    }
                    previousValue = value;
                }
                if (!first && samples[samples.Length - 1].Seconds > previousTime) target.Points.AddXY(samples[samples.Length - 1].Seconds, previousValue);
                chart.Series.Add(target);
            }
            if (signals[2].Checked)
                for (int a = 0; a < axes.Length; a++) if (axes[a].Checked && chartAxes[a].Checked)
                {
                    var actual = new Series("axis" + a + "signal2") { LegendText = ui.F("Analysis", "series_name", "axis", axes[a].Text, "signal", signals[2].Text), ChartType = SeriesChartType.Line, Color = colors[a], BorderWidth = 2, BorderDashStyle = ChartDashStyle.Solid };
                    foreach (Sample sample in samples) actual.Points.AddXY(sample.Seconds, sample.Actual[a]);
                    chart.Series.Add(actual);
                }
        }
        async void RefreshCompletedStepResponse()
        {
            if (refreshingStepResponse || string.IsNullOrEmpty(pendingStepResponseFile)) return;
            string file = pendingStepResponseFile;
            refreshingStepResponse = true;
            try
            {
                if (await RefreshFiles(false, file)) loadedStepResponseFile = file;
            }
            finally
            {
                refreshingStepResponse = false;
                if (!IsDisposed)
                {
                    if (stepStatus != null) UpdateStepControls(stepStatus);
                    // Coalesce a newer completion received during an IPC call.
                    // A failed attempt at the same file retries on the next poll.
                    if (!string.IsNullOrEmpty(pendingStepResponseFile) && pendingStepResponseFile != file && pendingStepResponseFile != loadedStepResponseFile)
                        RefreshCompletedStepResponse();
                }
            }
        }
        void UpdateStepControls(Status s)
        {
            bool ready = s.StepResponse && !s.Busy && !commandPending && !refreshingStepResponse;
            start.Enabled = ready && groups.Any(g => g.Checked);
            height.Enabled = pauseSeconds.Enabled = ready;
            foreach (RadioButton group in groups) group.Enabled = ready;
            files.Enabled = ready;
        }
        public void UpdateStatus(Status s)
        {
            if (stepResponse)
            {
                if (start == null) return;
                stepStatus = s;
                pendingStepResponseFile = s.StepResponseFile;
                if (shown && !refreshingStepResponse && !string.IsNullOrEmpty(pendingStepResponseFile) && pendingStepResponseFile != loadedStepResponseFile)
                    RefreshCompletedStepResponse();
                UpdateStepControls(s);
                return;
            }
            bool valid = samples.Length > 0 && s.Analysis && !s.Busy;
            play.Enabled = valid && s.Playback != "playing" && s.Mode != "center"; pause.Enabled = s.Playback == "playing"; stop.Enabled = s.Playback != "stopped";
            foreach (Button button in seek) button.Enabled = valid && s.Playback != "playing";
            files.Enabled = s.Playback == "stopped";
            foreach (CheckBox axis in axes) axis.Enabled = s.Playback == "stopped";
            if (!string.IsNullOrEmpty(s.PlaybackFile)) status.Text = ui.F("Analysis", "playback_status", "file", s.PlaybackFile, "state", ui.T("Analysis", "playback_" + s.Playback), "seconds", s.PlaybackSeconds);
            var area = chart.ChartAreas[0]; area.AxisX.StripLines.Clear();
            if (samples.Length > 0 && s.PlaybackFile == (string)files.SelectedItem) area.AxisX.StripLines.Add(new StripLine { IntervalOffset = s.PlaybackSeconds, StripWidth = .015, BackColor = Color.Red });
        }
    }
}
