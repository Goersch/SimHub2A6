using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Forms.DataVisualization.Charting;

namespace SimHub2SimRig.Accelerometer
{
    public sealed partial class MainForm : Form
    {
        readonly Settings settings;
        readonly Language language;
        readonly Func<string, ITransport> transportFactory;
        readonly ComboBox ports = new ComboBox { Name = "espPort", DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
        readonly Button connect = new Button { Name = "connect", AutoSize = true };
        readonly Button refresh = new Button { Name = "refreshPorts", AutoSize = true };
        readonly Button firmware = new Button { Name = "uploadFirmware", AutoSize = true };
        readonly Button recording = new Button { Name = "recording", AutoSize = true };
        readonly Label recordingStatus = new Label { Name = "recordingStatus", AutoSize = true, MaximumSize = new Size(1600, 0) };
        readonly RecordingControl recordingControl;
        readonly ComRecordingMonitor comRecording;
        readonly PositionMonitor positionMonitor;
        readonly RadioButton positionMode = new RadioButton { Name = "positionMode", AutoSize = true, Visible = false };
        readonly CheckBox[] visibleAxes = new CheckBox[3];
        readonly NumericUpDown max = new NumericUpDown { Name = "max", Width = 100, DecimalPlaces = 0, Maximum = Settings.ThresholdLimit };
        readonly NumericUpDown maxmax = new NumericUpDown { Name = "maxmax", Width = 100, DecimalPlaces = 0, Maximum = Settings.ThresholdLimit };
        readonly CheckBox filtered = new CheckBox { Name = "useFilteredValues", AutoSize = true, Checked = true };
        readonly RadioButton accelerationMode = new RadioButton { Name = "accelerationMode", AutoSize = true, Checked = true };
        readonly RadioButton angleMode = new RadioButton { Name = "angleMode", AutoSize = true };
        bool updatingThresholds;
        Sample[] displayedSamples = new Sample[0];
        readonly Queue<Sample> displayHistory = new Queue<Sample>();
        Session displaySession;
        long displayCursor, displaySkipped;
        ulong displayNewest;
        readonly TextBox cli = new TextBox { Name = "arduinoCli", Width = 310 };
        readonly TextBox board = new TextBox { Name = "boardFqbn", Width = 420 };
        readonly TrackBar window = new TrackBar { Name = "timeWindow", Minimum = 1, Maximum = 60, Value = 10, Width = 280, TickFrequency = 5, AutoSize = false, Height = 32 };
        readonly Label windowText = new Label { Name = "timeWindowLabel", AutoSize = true, Padding = new Padding(0, 7, 0, 0) };
        readonly Label status = new Label { Name = "connectionStatus", AutoSize = true, MaximumSize = new Size(1600, 0) };
        readonly Label statistics = new Label { Name = "statistics", AutoSize = true, MaximumSize = new Size(1600, 0) };
        readonly TextBox toolOutput = new TextBox { Name = "firmwareOutput", Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill };
        readonly Chart[] charts = new Chart[4];
        static readonly string[] ThresholdSeriesNames = { "threshold_max_positive", "threshold_max_negative", "threshold_maxmax_positive", "threshold_maxmax_negative" };
        readonly Timer timer = new Timer();
        readonly Timer reconnectTimer = new Timer { Interval = 10000 };
        Form firmwareWindow;
        readonly Label firmwareStatus = new Label { Name = "firmwareStatus", AutoSize = true, Dock = DockStyle.Fill };
        readonly ConcurrentQueue<string> output = new ConcurrentQueue<string>();
        readonly ConcurrentQueue<string> firmwareStages = new ConcurrentQueue<string>();
        Session session;
        FirmwareTool tool;
        Task upload, firmwareOperation, connectionOperation;
        bool busy, closing, closeRequested, disconnecting;
        string operationStatus;
        public MainForm(Settings settings, Language language)
            : this(settings, language, port => new SerialTransport(port, settings.Baud)) { }
        public MainForm(Settings settings, Language language, Func<string, ITransport> transportFactory)
            : this(settings, language, transportFactory, () => ComRecordingState.Read(new SimHub2SimRig.Shared.ComClient())) { }
        public MainForm(Settings settings, Language language, Func<string, ITransport> transportFactory, Func<ComRecordingState> comStatus)
            : this(settings, language, transportFactory, comStatus, () => PositionMonitor.Read(new SimHub2SimRig.Shared.ComClient())) { }
        public MainForm(Settings settings, Language language, Func<string, ITransport> transportFactory, Func<ComRecordingState> comStatus, Func<SimHub2SimRig.Shared.PositionTelemetry> positions)
        {
            this.settings = settings; this.language = language; this.transportFactory = transportFactory;
            filtered.Text = language.T("use_filtered");
            accelerationMode.Text = language.T("acceleration");
            angleMode.Text = language.T("angles");
            positionMode.Text = language.T("positions");
            recordingControl = new RecordingControl();
            Name = "accelerometerMain"; Text = language.T("title"); Font = new Font("Segoe UI", 9);
            Size = new Size(1360, 960); MinimumSize = new Size(960, 760); StartPosition = FormStartPosition.CenterScreen;
            var layout = new TableLayoutPanel { Name = "measurementLayout", Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(12) };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var statusRow = new RowStyle(SizeType.Absolute, Font.Height * 4 + 18);
            layout.RowStyles.Add(statusRow);
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Controls.Add(layout);
            // Text may wrap or grow, but live status changes never resize the charts.
            var statusArea = new Panel { Name = "measurementStatusArea", Dock = DockStyle.Fill, AutoScroll = true, Margin = Padding.Empty };
            var statusText = new TableLayoutPanel { Name = "measurementStatusText", Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
            statusText.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 3; i++) statusText.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            statusArea.Controls.Add(statusText);
            layout.Controls.Add(statusArea, 0, 1);
            int statusWidth = -1;
            Action fitText = () => {
                if (statusWidth == statusArea.Width) return;
                statusWidth = statusArea.Width;
                int width = Math.Max(1, statusArea.Width - SystemInformation.VerticalScrollBarWidth - status.Margin.Horizontal);
                status.MaximumSize = statistics.MaximumSize = recordingStatus.MaximumSize = new Size(width, 0);
                statusRow.Height = CompactStatusHeight(width);
            };
            statusArea.SizeChanged += (s, e) => fitText(); fitText();
            CreateFirmwareWindow();
            var menu = new MenuStrip { Name = "mainMenu" };
            CreateSettingsWindow();
            var fileMenu = new ToolStripMenuItem(language.T("menu_file")) { Name = "fileMenu" };
            var settingsMenu = new ToolStripMenuItem(language.T("menu_settings")) { Name = "settingsMenu" };
            settingsMenu.Click += (s, e) => { if (!settingsWindow.Visible) settingsWindow.Show(this); settingsWindow.Activate(); };
            fileMenu.DropDownItems.Add(settingsMenu); menu.Items.Add(fileMenu);
            var toolsMenu = new ToolStripMenuItem(language.T("menu_tools")) { Name = "toolsMenu" };
            var firmwareMenu = new ToolStripMenuItem(language.T("menu_firmware")) { Name = "firmwareMenu" };
            firmwareMenu.Click += (s, e) => { if (!firmwareWindow.Visible) firmwareWindow.Show(this); firmwareWindow.Activate(); };
            toolsMenu.DropDownItems.Add(firmwareMenu); menu.Items.Add(toolsMenu);
            MainMenuStrip = menu; Controls.Add(menu);
            var time = Flow(); window.Value = settings.WindowSeconds;
            time.Controls.Add(LabelFor("window", window)); time.Controls.Add(window); time.Controls.Add(windowText); layout.Controls.Add(time, 0, 0);
            time.Controls.Add(recording);
            recording.Click += (s, e) => { recordingControl.Toggle(session); RefreshView(); };
            time.Controls.Add(filtered);
            var chartMode = new GroupBox { Name = "chartMode", Text = language.T("chart_type"), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            var chartModeOptions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
            chartModeOptions.Controls.Add(accelerationMode); chartModeOptions.Controls.Add(angleMode); chartModeOptions.Controls.Add(positionMode); chartMode.Controls.Add(chartModeOptions);
            time.Controls.Add(chartMode);
            string[] axisKeys = { "axis_x", "axis_y", "axis_z" };
            for (int axis = 0; axis < 3; axis++) {
                var selection = new CheckBox { Name = "show_" + axisKeys[axis], Text = language.T(axisKeys[axis]), AutoSize = true, Checked = true };
                visibleAxes[axis] = selection; time.Controls.Add(selection);
                selection.CheckedChanged += (s, e) => ShowSamples(displayedSamples);
            }
            statusText.Controls.Add(status, 0, 0); statusText.Controls.Add(statistics, 0, 1);
            statusText.Controls.Add(recordingStatus, 0, 2);
            var grid = new TableLayoutPanel { Name = "sensorCharts", Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
            for (int i = 0; i < 2; i++) { grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50)); }
            // Rear ports are ordered HR, HL; display the charts in vehicle layout.
            for (int i = 0; i < 4; i++) { charts[i] = CreateChart(i); grid.Controls.Add(charts[i], i < 2 ? i : 3 - i, i / 2); }
            layout.Controls.Add(grid, 0, 2);
            max.ValueChanged += (s, e) => SaveThresholds();
            maxmax.ValueChanged += (s, e) => SaveThresholds();
            refresh.Click += (s, e) => RefreshPorts();
            connect.Click += async (s, e) => { connectionOperation = ToggleConnection(); await connectionOperation; };
            firmware.Click += async (s, e) => { firmwareOperation = UploadFirmware(); await firmwareOperation; };
            window.ValueChanged += (s, e) => RefreshView();
            accelerationMode.CheckedChanged += (s, e) => { if (accelerationMode.Checked) UpdateChartMode(); };
            angleMode.CheckedChanged += (s, e) => { if (angleMode.Checked) UpdateChartMode(); };
            positionMode.CheckedChanged += (s, e) => { if (positionMode.Checked) UpdateChartMode(); };
            filtered.CheckedChanged += (s, e) => {
                ShowSamples(displayedSamples);
            };
            timer.Interval = settings.RefreshMs; timer.Tick += (s, e) => RefreshView();
            reconnectTimer.Tick += (s, e) => TryReconnect();
            Shown += (s, e) => { TryReconnect(); reconnectTimer.Start(); };
            FormClosing += OnClosing;
            comRecording = new ComRecordingMonitor(comStatus);
            positionMonitor = new PositionMonitor(positions, sample => {
                Session active = System.Threading.Interlocked.CompareExchange(ref session, null, null);
                if (active != null) active.RecordPositions(sample);
            });
            RefreshPorts(); RefreshView(); timer.Start();
        }
        FlowLayoutPanel Flow() { return new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = new Padding(0, 0, 0, 4) }; }
        Label LabelFor(string key, Control control) { return new Label { Name = control.Name + "Caption", Text = language.T(key), AutoSize = true, Padding = new Padding(0, 7, 0, 0) }; }
        void SaveThresholds()
        {
            if (updatingThresholds) return;
            try { settings.SaveThresholds(max.Value, maxmax.Value); }
            catch (Exception error) {
                updatingThresholds = true;
                try { max.Value = settings.Max; maxmax.Value = settings.MaxMax; }
                finally { updatingThresholds = false; }
                operationStatus = language.Error(error); status.Text = operationStatus; firmwareStatus.Text = operationStatus;
            }
            ShowSamples(displayedSamples);
        }
        Chart CreateChart(int sensor)
        {
            var chart = new Chart { Name = "sensor" + sensor, Dock = DockStyle.Fill, BackColor = Color.White, Margin = new Padding(4) };
            chart.Titles.Add(new Title(language.F("sensor_chart_title", "sensor", language.AxisName(settings.ChartAxes[sensor]), "unit", language.T("acceleration_unit"))) { Name = "sensorTitle", Alignment = ContentAlignment.MiddleLeft });
            var area = new ChartArea("acceleration");
            area.AxisX.Title = language.T("time_axis"); area.AxisX.Minimum = -window.Value; area.AxisX.Maximum = 0;
            area.AxisY.Title = language.T("acceleration_unit_symbol");
            area.AxisY.IsStartedFromZero = false;
            area.AxisY.IntervalAutoMode = IntervalAutoMode.VariableCount;
            area.AxisY.LabelAutoFitMinFontSize = 8;
            area.AxisX.MajorGrid.LineColor = area.AxisY.MajorGrid.LineColor = Color.Gainsboro;
            chart.ChartAreas.Add(area); chart.Legends.Add(new Legend("axes") { LegendStyle = LegendStyle.Row, IsTextAutoFit = false, IsEquallySpacedItems = false, ItemColumnSpacing = 0 });
            string[] axes = { "x", "y", "z" }; Color[] colors = { Color.Crimson, Color.ForestGreen, Color.RoyalBlue };
            for (int axis = 0; axis < 3; axis++) chart.Series.Add(new Series("axis_" + axes[axis]) { LegendText = language.T("axis_" + axes[axis]), ChartType = SeriesChartType.FastLine, BorderWidth = 2, Color = colors[axis] });
            // A one-pixel dark edge keeps yellow thresholds visible on yellow alerts.
            for (int i = 0; i < ThresholdSeriesNames.Length; i++)
                chart.Series.Add(new Series(ThresholdSeriesNames[i]) { IsVisibleInLegend = false, ChartType = SeriesChartType.Line, BorderWidth = 1, BorderDashStyle = ChartDashStyle.Dash, Color = i < 2 ? Color.Yellow : Color.Red, ShadowOffset = 1, ShadowColor = Color.DimGray });
            Color[] positionColors = { Color.Crimson, Color.ForestGreen, Color.RoyalBlue, Color.DarkOrange, Color.Purple, Color.Teal, Color.Sienna };
            for (int axis = 1; axis <= 7; axis++)
                chart.Series.Add(new Series("position_" + axis) { LegendText = language.AxisName(axis), ChartType = SeriesChartType.FastLine, BorderWidth = 2, Color = positionColors[axis - 1], Enabled = false, IsVisibleInLegend = false });
            chart.SizeChanged += (s, e) => LayoutChartHeader(chart);
            LayoutChartHeader(chart);
            return chart;
        }
        void LayoutChartHeader(Chart chart)
        {
            if (chart.Width < 40 || chart.Height < 40) return;
            Title title = chart.Titles["sensorTitle"]; Legend legend = chart.Legends["axes"];
            int width = chart.ClientSize.Width, height = chart.ClientSize.Height;
            int legendWidth = chart.Series.Where(s => s.IsVisibleInLegend).Sum(s => TextRenderer.MeasureText(s.LegendText, legend.Font).Width + 48) + 24;
            int rowHeight = Math.Max(TextRenderer.MeasureText(title.Text, title.Font).Height, TextRenderer.MeasureText("X", legend.Font).Height) + 12;
            bool oneRow = TextRenderer.MeasureText(title.Text, title.Font).Width + legendWidth + 16 <= width;
            if (!oneRow) legendWidth = width - 12;
            int titleWidth = oneRow ? width - legendWidth - 12 : width - 12;
            int titleHeight = oneRow ? rowHeight : Math.Max(rowHeight, TextRenderer.MeasureText(title.Text, title.Font, new Size(titleWidth, int.MaxValue), TextFormatFlags.WordBreak).Height + 8);
            int legendTop = oneRow ? 2 : titleHeight;
            int legendRows = Math.Max(1, (int)Math.Ceiling(chart.Series.Where(s => s.IsVisibleInLegend).Sum(s => TextRenderer.MeasureText(s.LegendText, legend.Font).Width + 48) / (double)Math.Max(1, width - 36)));
            int legendHeight = oneRow ? rowHeight : rowHeight * legendRows;
            legend.LegendStyle = LegendStyle.Table; legend.TableStyle = LegendTableStyle.Wide;
            int headerHeight = Math.Min(height - 40, oneRow ? rowHeight + 4 : titleHeight + legendHeight + 2);
            title.Position = new ElementPosition(100f * 6 / width, 100f * 2 / height, 100f * titleWidth / width, 100f * titleHeight / height);
            legend.Position = new ElementPosition(100f * Math.Max(6, width - legendWidth - 6) / width, 100f * legendTop / height, 100f * Math.Min(legendWidth, width - 12) / width, 100f * Math.Min(legendHeight, height - legendTop - 40) / height);
            chart.ChartAreas[0].Position = new ElementPosition(0, 100f * headerHeight / height, 100, 100f * (height - headerHeight) / height);
        }
        void RefreshPorts()
        {
            try
            {
                string selected = Convert.ToString(ports.SelectedItem); if (selected.Length == 0) selected = settings.Port;
                ports.Items.Clear(); ports.Items.AddRange(SerialPort.GetPortNames().OrderBy(p => p, StringComparer.OrdinalIgnoreCase).Cast<object>().ToArray());
                if (selected.Length != 0 && !ports.Items.Contains(selected)) ports.Items.Add(selected);
                if (ports.Items.Contains(selected)) ports.SelectedItem = selected;
                else if (ports.Items.Count == 1) ports.SelectedIndex = 0;
            }
            catch (Exception error) { operationStatus = language.Error(error); }
        }
        async Task Disconnect()
        {
            if (session == null) return;
            disconnecting = true;
            try { await Task.Run(() => session.Dispose()); }
            finally { disconnecting = false; }
        }
        async Task ToggleConnection()
        {
            if (busy || disconnecting || closeRequested) return;
            try
            {
                if (session != null && session.Snapshot(false).Running) { await Disconnect(); operationStatus = null; }
                else
                {
                    string portName = Convert.ToString(ports.SelectedItem);
                    if (portName.Length == 0) { operationStatus = language.T("select_port"); RefreshView(); return; }
                    settings.SavePort(portName);
                    StartConnection(portName);
                }
            }
            catch (Exception error) { operationStatus = language.Error(error); }
            RefreshView();
        }
        void StartConnection(string portName)
        {
            if (session != null) { session.Dispose(); session = null; }
            session = new Session(settings, transportFactory(portName)); operationStatus = null; session.Start();
            // Every attempt, including a manual connection, starts a fresh retry interval.
            reconnectTimer.Stop(); reconnectTimer.Start();
        }
        void TryReconnect()
        {
            if (busy || disconnecting || closeRequested || settings.Port.Length == 0 ||
                (session != null && session.Snapshot(false).Running)) return;
            try { StartConnection(settings.Port); }
            catch (Exception error) { operationStatus = language.Error(error); }
            RefreshView();
        }
        async Task UploadFirmware()
        {
            if (busy || disconnecting || closeRequested) return;
            string portName = Convert.ToString(ports.SelectedItem);
            if (portName.Length == 0) { operationStatus = language.T("select_port"); RefreshView(); return; }
            if (string.IsNullOrWhiteSpace(board.Text)) { operationStatus = language.T("select_board"); RefreshView(); return; }
            busy = true; string executable = cli.Text, fqbn = board.Text;
            try
            {
                await Disconnect();
                if (closeRequested || IsDisposed) return;
                toolOutput.Clear(); tool = new FirmwareTool(); operationStatus = language.T("firmware_compiling"); RefreshView();
                upload = Task.Run(() => tool.CompileAndUpload(settings.Root, executable, fqbn, portName,
                    line => { output.Enqueue(line); while (output.Count > 500) { string removed; output.TryDequeue(out removed); } },
                    uploading => {
                        string stage = language.T(uploading ? "firmware_uploading" : "firmware_compiling");
                        firmwareStages.Enqueue(stage); output.Enqueue(stage);
                    }));
                await upload;
                if (!closeRequested && !IsDisposed) { operationStatus = language.T("firmware_complete"); RefreshPorts(); }
            }
            catch (OperationCanceledException) { operationStatus = language.T("firmware_cancelled"); }
            catch (Exception error) { operationStatus = language.Error(error); }
            finally { if (tool != null) { tool.Dispose(); tool = null; } busy = false; RefreshView(); }
        }
        public void ShowSamples(Sample[] samples)
        {
            displayedSamples = samples;
            if (positionMode.Checked) { ShowPositionCharts(); return; }
            bool angles = angleMode.Checked;
            ulong newest = samples.Length == 0 ? 0 : samples.Max(s => s.EspUs);
            // Samples and chart axes remain in m/s²; settings are whole mm/s².
            double warning = (double)max.Value / 1000.0, alarm = (double)maxmax.Value / 1000.0;
            double[] thresholds = { warning, -warning, alarm, -alarm };
            for (int sensor = 0; sensor < 4; sensor++)
            {
                Chart chart = charts[sensor]; chart.ChartAreas[0].AxisX.Minimum = -window.Value; chart.ChartAreas[0].AxisX.Maximum = 0; chart.ChartAreas[0].AxisX.Interval = Math.Max(0.2, window.Value / 5.0);
                if (angles)
                {
                    chart.ChartAreas[0].AxisY.Minimum = -180;
                    chart.ChartAreas[0].AxisY.Maximum = 180;
                    chart.ChartAreas[0].AxisY.Interval = 60;
                }
                else
                {
                    chart.ChartAreas[0].AxisY.Minimum = double.NaN;
                    chart.ChartAreas[0].AxisY.Maximum = double.NaN;
                    chart.ChartAreas[0].AxisY.Interval = 0;
                }
                chart.Titles["sensorTitle"].Text = language.F("sensor_chart_title", "sensor", language.AxisName(settings.ChartAxes[sensor]), "unit", language.T(angles ? "angle_unit" : "acceleration_unit"));
                chart.ChartAreas[0].AxisY.Title = language.T(angles ? "angle_unit_symbol" : "acceleration_unit_symbol");
                LayoutChartHeader(chart);
                Sample[] visible = ChartData.Visible(samples, sensor, newest, window.Value);
                bool ready = visible.Length > 0;
                Sample latest = ready ? visible[visible.Length - 1] : null;
                double peak = latest == null ? 0 : Enumerable.Range(0, 3).Max(axis =>
                    angles
                        ? Math.Abs(latest.Angles[axis])
                        : Math.Abs(filtered.Checked ? latest.DynamicValues[axis] : latest.Values[axis]));
                Color background = !angles && peak > alarm ? Color.Orange : !angles && peak > warning ? Color.Yellow : Color.White;
                chart.BackColor = chart.ChartAreas[0].BackColor = chart.Legends[0].BackColor = background;
                for (int axis = 0; axis < 3; axis++)
                {
                    Series series = chart.Series[axis]; series.Points.Clear();
                    series.Enabled = series.IsVisibleInLegend = visibleAxes[axis].Checked;
                    if (ready)
                        foreach (PlotPoint point in ChartData.ReduceVisible(visible, axis, newest, window.Value, Math.Max(100, chart.Width), filtered.Checked, angles))
                            series.Points.Add(new DataPoint(point.X, point.Y) { IsEmpty = point.Gap });
                }
                for (int axis = 1; axis <= 7; axis++) {
                    Series series = chart.Series["position_" + axis]; series.Points.Clear(); series.Enabled = series.IsVisibleInLegend = false;
                }
                for (int i = 0; i < ThresholdSeriesNames.Length; i++)
                {
                    Series limit = chart.Series[ThresholdSeriesNames[i]]; limit.Points.Clear(); limit.Enabled = !angles;
                    if (!angles) { limit.Points.AddXY(-window.Value, thresholds[i]); limit.Points.AddXY(0, thresholds[i]); }
                }
                LayoutChartHeader(chart); chart.ChartAreas[0].RecalculateAxesScale();
            }
        }
        void ShowPositionCharts()
        {
            PositionSample[] samples = positionMonitor == null ? new PositionSample[0] : positionMonitor.Snapshot();
            long now = ClockSync.MonotonicUs;
            int[] selected = settings.ChartAxes;
            for (int sensor = 0; sensor < 4; sensor++) {
                Chart chart = charts[sensor]; var area = chart.ChartAreas[0];
                area.AxisX.Minimum = -window.Value; area.AxisX.Maximum = 0; area.AxisX.Interval = Math.Max(0.2, window.Value / 5.0);
                area.AxisY.Minimum = -100; area.AxisY.Maximum = 100; area.AxisY.Interval = 50; area.AxisY.Title = language.T("position_unit_symbol");
                chart.Titles["sensorTitle"].Text = language.F("sensor_chart_title", "sensor", language.AxisName(settings.ChartAxes[sensor]), "unit", language.T("position_unit"));
                chart.BackColor = area.BackColor = chart.Legends[0].BackColor = Color.White;
                foreach (Series series in chart.Series) { series.Points.Clear(); series.Enabled = series.IsVisibleInLegend = false; }
                int axis = selected[sensor];
                {
                    Series series = chart.Series["position_" + axis]; series.Enabled = series.IsVisibleInLegend = true;
                    long previous = 0;
                    foreach (PositionSample sample in samples) {
                        double seconds = (sample.MonotonicUs - now) / 1000000.0;
                        if (seconds < -window.Value || seconds > 0) continue;
                        if (previous != 0 && sample.MonotonicUs - previous > 150000)
                            series.Points.Add(new DataPoint(seconds - 0.000001, 0) { IsEmpty = true });
                        series.Points.AddXY(seconds, sample.Target[axis - 1]); previous = sample.MonotonicUs;
                    }
                }
                LayoutChartHeader(chart); area.RecalculateAxesScale();
            }
        }
        void UpdateChartMode()
        {
            filtered.Enabled = !angleMode.Checked && !positionMode.Checked;
            foreach (CheckBox axis in visibleAxes) axis.Enabled = !positionMode.Checked;
            ShowSamples(displayedSamples);
        }
        void RefreshView()
        {
            if (IsDisposed || closeRequested) return;
            bool positionsAvailable = positionMonitor != null && positionMonitor.Available;
            if (!positionsAvailable && positionMode.Checked) accelerationMode.Checked = true;
            positionMode.Visible = positionsAvailable;
            string line;
            while (output.TryDequeue(out line)) toolOutput.AppendText(line + Environment.NewLine);
            while (firmwareStages.TryDequeue(out line))
                if (busy && upload != null && !upload.IsCompleted) operationStatus = line;
            if (toolOutput.TextLength > 30000) toolOutput.Text = toolOutput.Text.Substring(toolOutput.TextLength - 25000);
            recordingControl.Update(session, comRecording.State);
            ShowSession(DisplaySnapshot());
        }
        SessionView DisplaySnapshot()
        {
            if (displaySession != session) {
                displaySession = session; displayHistory.Clear(); displayCursor = displaySkipped = 0; displayNewest = 0;
            }
            if (session == null) return null;
            long skipped;
            Sample[] added = session.ReadSamples(ref displayCursor, out skipped); displaySkipped += skipped;
            foreach (Sample sample in added) {
                displayHistory.Enqueue(sample);
                if (sample.EspUs > displayNewest) displayNewest = sample.EspUs;
            }
            ulong oldest = displayNewest > 61000000 ? displayNewest - 61000000 : 0;
            while (displayHistory.Count > 0 && (displayHistory.Peek().EspUs < oldest || displayHistory.Count > 244000)) displayHistory.Dequeue();
            ulong start = displayNewest > (ulong)window.Value * 1000000 ? displayNewest - (ulong)window.Value * 1000000 : 0;
            SessionView view = session.Snapshot(false);
            view.Samples = displayHistory.Where(sample => sample.EspUs >= start).ToArray();
            return view;
        }
        string StatisticsText(SessionView view)
        {
            string sensors = view.Device == null ? language.T("unknown") : string.Join(", ", Enumerable.Range(0, 4).Where(i => (view.Device.SensorMask & (1 << i)) != 0).Select(i => language.T("sensor_" + CsvLog.SensorCode(i).ToLowerInvariant())));
            string statisticsText = language.F("statistics", "sensors", sensors, "rate", view.Device == null ? 0 : view.Device.Rate, "samples", view.Received, "missing", view.Missing, "dropped", view.DeviceDropped, "rejected", view.Rejected, "overruns", view.Overruns, "sync", language.T(view.Synchronized ? "clock_ok" : "clock_pending"), "rtt", view.RoundTripMs);
            TransportStatistics transport = view.Transport;
            statisticsText += Environment.NewLine + (transport == null ? language.T("transport_pending") : language.F("transport_statistics",
                "link", language.T(transport.NativeUsb ? "link_usb" : "link_uart"), "interval", transport.RecordIntervalSamples,
                "used", transport.QueueUsed, "capacity", transport.QueueCapacity, "peak", transport.QueuePeak,
                "memory", language.T(transport.QueueInPsram ? "memory_psram" : "memory_internal"),
                "tx", transport.TxBytesPerSecond / 1000.0, "tx_samples", transport.TxSamplesPerSecond,
                "rx", view.ReceiveBytesPerSecond / 1000.0, "rx_samples", view.ReceiveSamplesPerSecond,
                "send_ms", transport.MaxSendUs / 1000.0, "errors", transport.ShortWrites, "skipped", displaySkipped));
            if (view.Device != null && !view.Device.NativeUsb && view.Device.Baud > 0 && view.Device.BlockSize > 0 && view.Device.RecordIntervalSamples > 0) {
                int count = Enumerable.Range(0, 4).Count(i => (view.Device.SensorMask & (1 << i)) != 0);
                double needed = (Protocol.SampleBytes + (Protocol.BlockHeaderBytes + 16.0) / view.Device.BlockSize) * count * view.Device.Rate / view.Device.RecordIntervalSamples + 100;
                if (needed > view.Device.Baud / 10.0)
                    statisticsText += Environment.NewLine + language.T("uart_bandwidth");
            }
            return statisticsText;
        }
        int CompactStatusHeight(int width)
        {
            // Measure a normal full summary only when the viewport changes, never on a live refresh.
            var example = new SessionView {
                Device = new DeviceInfo { SensorMask = 15, Rate = 800, NativeUsb = true, BlockSize = 32, Baud = 921600, RecordIntervalSamples = 3 },
                Synchronized = true, Received = 9999999, Missing = 0, DeviceDropped = 0, Rejected = 0, Overruns = 0, RoundTripMs = 9.99,
                Transport = new TransportStatistics { NativeUsb = true, QueueInPsram = true, QueueCapacity = 8192, QueuePeak = 8192, RecordIntervalSamples = 3, TxBytesPerSecond = 133000, TxSamplesPerSecond = 3200, MaxSendUs = 25000 },
                ReceiveBytesPerSecond = 133000, ReceiveSamplesPerSecond = 3200
            };
            string summary = language.F("recording_summary", "state", language.T("recording_idle"), "sync", language.T("com_unavailable"), "file", language.T("no_recording_file"));
            TextFormatFlags flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
            int height = TextRenderer.MeasureText(language.T("receiving"), Font, new Size(width, int.MaxValue), flags).Height +
                TextRenderer.MeasureText(StatisticsText(example), Font, new Size(width, int.MaxValue), flags).Height +
                TextRenderer.MeasureText(summary, Font, new Size(width, int.MaxValue), flags).Height +
                status.Margin.Vertical + statistics.Margin.Vertical + recordingStatus.Margin.Vertical;
            int margins = status.Margin.Vertical + statistics.Margin.Vertical + recordingStatus.Margin.Vertical;
            return Math.Max(Font.Height * 4 + margins, Math.Min(Font.Height * 6 + margins, height));
        }
        public void ShowSession(SessionView view)
        {
            bool running = view != null && view.Running;
            bool requested = view != null && view.RecordingRequested;
            recording.Text = language.T(requested ? "recording_stop" : "recording_start");
            recording.Enabled = running && view.Streaming && !busy && !disconnecting;
            recordingStatus.Text = language.F("recording_summary", "state", language.T(recordingControl.WaitingForComStart ? "recording_waiting" : view != null && view.Recording ? "recording_active" : requested ? "recording_starting" : "recording_idle"), "sync", language.T(comRecording.State.Available ? "com_available" : "com_unavailable"), "file", view == null || view.FilePath == null ? language.T("no_recording_file") : view.FilePath);
            connect.Text = language.T(running ? "disconnect" : "connect");
            ports.Enabled = refresh.Enabled = !running && !busy && !disconnecting;
            connect.Enabled = !busy && !disconnecting; firmware.Enabled = !busy && !disconnecting;
            cli.Enabled = board.Enabled = !busy;
            windowText.Text = language.F("window_value", "seconds", window.Value);
            if (operationStatus != null) status.Text = operationStatus;
            else if (view != null && view.Error != null) status.Text = language.Error(view.Error);
            else status.Text = language.T(!running ? "disconnected" : view.Device == null ? "connecting" : !view.Streaming ? "synchronizing" : "receiving");
            firmwareStatus.Text = status.Text;
            status.ForeColor = view != null && view.Error != null ? Color.Firebrick : SystemColors.ControlText;
            if (view != null)
            {
                statistics.Text = StatisticsText(view);
                ShowSamples(view.Samples);
            }
            else { statistics.Text = language.T("idle_hint"); ShowSamples(new Sample[0]); }
        }
        async void OnClosing(object sender, FormClosingEventArgs e)
        {
            if (closing) return;
            e.Cancel = true;
            if (closeRequested) return;
            closeRequested = true; Enabled = false; timer.Stop(); reconnectTimer.Stop();
            try
            {
                if (tool != null) tool.Dispose();
                // Await the UI workflows too, so no continuation touches controls after disposal.
                if (firmwareOperation != null) await firmwareOperation;
                if (connectionOperation != null) await connectionOperation;
                await Disconnect();
                closing = true; firmwareWindow.Close(); settingsWindow.Close(); Close();
            }
            catch (Exception error) { closeRequested = false; Enabled = true; operationStatus = language.Error(error); timer.Start(); reconnectTimer.Start(); RefreshView(); }
        }
        protected override void Dispose(bool disposing) { if (disposing) { timer.Dispose(); reconnectTimer.Dispose(); if (comRecording != null) comRecording.Dispose(); if (positionMonitor != null) positionMonitor.Dispose(); if (firmwareWindow != null) firmwareWindow.Dispose(); if (settingsWindow != null) settingsWindow.Dispose(); } base.Dispose(disposing); }
    }
}
