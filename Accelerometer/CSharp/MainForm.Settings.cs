using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace SimHub2SimRig.Accelerometer
{
    public sealed partial class MainForm
    {
        Form settingsWindow;
        readonly RadioButton[,] assignedAxes = new RadioButton[4, 7];
        bool updatingAxes;
        void CreateSettingsWindow()
        {
            settingsWindow = new Form {
                Name = "accelerometerSettings", Text = language.T("menu_settings"), Font = Font,
                Size = new Size(800, 600), MinimumSize = new Size(640, 480),
                StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false
            };
            var scroll = new Panel { Name = "settingsScroll", Dock = DockStyle.Fill, AutoScroll = true };
            var layout = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, RowCount = 6, Padding = new Padding(12) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int row = 0; row < 6; row++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            scroll.Controls.Add(layout); settingsWindow.Controls.Add(scroll);
            layout.SizeChanged += (s, e) => {
                scroll.AutoScrollMinSize = new Size(0, layout.Height);
                // Wrapping can change the content height inside an active parent
                // layout pass; refresh the scrollbar range after that pass ends.
                if (scroll.IsHandleCreated) scroll.BeginInvoke(new Action(() => { if (!scroll.IsDisposed) scroll.PerformLayout(); }));
            };
            var thresholds = Flow();
            max.Value = settings.Max; maxmax.Value = settings.MaxMax;
            thresholds.Controls.Add(LabelFor("max", max)); thresholds.Controls.Add(max);
            thresholds.Controls.Add(LabelFor("maxmax", maxmax)); thresholds.Controls.Add(maxmax);
            layout.Controls.Add(thresholds, 0, 0);
            var hint = new Label { Name = "assignmentHint", Text = language.T("position_assignment"), AutoSize = true, Dock = DockStyle.Fill };
            layout.Controls.Add(hint, 0, 1);
            int[] selected = settings.ChartAxes;
            int[] displayOrder = { 0, 1, 3, 2 };
            for (int row = 0; row < 4; row++) {
                int sensor = displayOrder[row];
                var group = new GroupBox { Name = "chartAxes" + sensor, Text = language.F("chart_group", "number", row + 1), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Padding = new Padding(8, 24, 8, 8) };
                var options = Flow();
                options.AutoSize = false;
                // A docked flow panel wraps as the dialog narrows. Reserve its
                // wrapped height explicitly so every selected axis stays reachable.
                options.SizeChanged += (s, e) => {
                    int height = options.GetPreferredSize(new Size(Math.Max(1, options.ClientSize.Width), 0)).Height + group.ClientSize.Height - options.Height;
                    if (group.MinimumSize.Height != height) {
                        group.MinimumSize = new Size(0, height);
                        if (group.IsHandleCreated) group.BeginInvoke(new Action(() => { if (!group.IsDisposed) group.PerformLayout(); }));
                    }
                };
                for (int axis = 1; axis <= 7; axis++) {
                    var box = new RadioButton { Name = "chart" + sensor + "Axis" + axis, Text = language.AxisName(axis), Checked = selected[sensor] == axis, AutoSize = true };
                    assignedAxes[sensor, axis - 1] = box; options.Controls.Add(box);
                    box.CheckedChanged += (s, e) => { if (box.Checked) SaveAxes(sensor); };
                }
                group.Controls.Add(options); layout.Controls.Add(group, 0, row + 2);
            }
            settingsWindow.FormClosing += (s, e) => { if (!closing) { e.Cancel = true; settingsWindow.Hide(); } };
        }
        void SaveAxes(int changedSensor)
        {
            if (updatingAxes) return;
            int[] axes = settings.ChartAxes;
            int previous = axes[changedSensor];
            int selected = Enumerable.Range(1, 7).Single(axis => assignedAxes[changedSensor, axis - 1].Checked);
            int owner = Array.IndexOf(axes, selected);
            if (owner >= 0 && owner != changedSensor) axes[owner] = previous;
            axes[changedSensor] = selected;
            updatingAxes = true;
            try { settings.SaveChartAxes(axes); }
            catch (Exception error) {
                operationStatus = language.Error(error); status.Text = operationStatus;
            }
            finally {
                try {
                    int[] saved = settings.ChartAxes;
                    for (int sensor = 0; sensor < 4; sensor++) assignedAxes[sensor, saved[sensor] - 1].Checked = true;
                }
                finally { updatingAxes = false; }
            }
            ShowSamples(displayedSamples);
        }
    }
}
