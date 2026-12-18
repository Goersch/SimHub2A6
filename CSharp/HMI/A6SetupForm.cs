using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using SimHub2SimRig.Shared;

namespace SimHub2SimRig.HMI
{
    public sealed class A6SetupForm : Form
    {
        readonly UiContext ui;
        readonly DataGridView table;
        readonly ComboBox filter;
        readonly CheckBox changedOnly;
        readonly ComboBox driveSelector;
        readonly TableLayoutPanel layout;
        readonly Button download;
        readonly Button upload;
        readonly ToolTip downloadTip = new ToolTip();
        bool downloading, reloading;
        string selectedGroup = "";
        bool changingFilter, selectedChangedOnly, filterRefreshPending;

        sealed class RowState
        {
            public string Group;
            public A6SetupParameter Parameter;
            public long[] Original;
        }

        public A6SetupForm(UiContext context)
        {
            ui = context;
            A6SetupData data = Json.Read<A6SetupData>(A6ParameterFiles.EnsureLocal(ui.Config.Root));
            ValidateCatalogue(data);
            Icon = AppIcon.Value; Name = "a6SetupDialog"; Text = ui.T("A6Setup", "title");
            Font = new Font("Segoe UI", 9); Size = new Size(1100, 780); MinimumSize = new Size(1000, 450);
            StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
            layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(12) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(layout);
            var filterPanel = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = new Padding(0, 0, 0, 8) };
            filterPanel.Controls.Add(new Label { Name = "parameterGroupLabel", Text = ui.T("A6Setup", "filter"), AutoSize = true, Margin = new Padding(0, 7, 12, 0) });
            filter = new ComboBox { Name = "parameterGroupFilter", DropDownStyle = ComboBoxStyle.DropDownList };
            filter.Items.Add(ui.T("A6Setup", "filter_all"));
            foreach (string group in data.Parameters.Keys.Select(key => key.Substring(0, 3)).Distinct().OrderBy(key => key, StringComparer.Ordinal)) filter.Items.Add(group);
            filter.Width = TextRenderer.MeasureText(new string('0', 6), Font, Size.Empty, TextFormatFlags.NoPadding).Width + SystemInformation.VerticalScrollBarWidth + 6;
            filter.DropDownWidth = Math.Max(filter.Width, filter.Items.Cast<string>().Max(item => TextRenderer.MeasureText(item, Font).Width) + SystemInformation.VerticalScrollBarWidth + 12);
            filter.SelectedIndex = 0;
            filterPanel.Controls.Add(filter);
            changedOnly = new CheckBox { Name = "editedChangedOnlyFilter", Text = ui.T("A6Setup", "changed_only"), AutoSize = true, Margin = new Padding(12, 6, 0, 0) };
            filterPanel.Controls.Add(changedOnly);
            filterPanel.Controls.Add(new Label { Name = "driveSelectorLabel", Text = ui.T("A6Setup", "selected_drive"), AutoSize = true, Margin = new Padding(12, 7, 8, 0) });
            driveSelector = new ComboBox { Name = "downloadDriveSelector", DropDownStyle = ComboBoxStyle.DropDownList, Width = 75 };
            for (int drive = 1; drive <= data.MaxDrives; drive++) driveSelector.Items.Add(drive);
            driveSelector.SelectedIndex = 0; filterPanel.Controls.Add(driveSelector);
            download = new Button { Name = "downloadParameters", Size = new Size(34, 28), AccessibleName = ui.T("A6Setup", "download"), Image = TransferImage(false) };
            downloadTip.SetToolTip(download, ui.T("A6Setup", "download"));
            download.Click += async (s, e) => await TransferParameters(false);
            filterPanel.Controls.Add(download);
            upload = new Button { Name = "uploadParameters", Size = download.Size, AccessibleName = ui.T("A6Setup", "upload"), Image = TransferImage(true), Enabled = false };
            downloadTip.SetToolTip(upload, ui.T("A6Setup", "upload"));
            upload.Click += async (s, e) => await TransferParameters(true);
            filterPanel.Controls.Add(upload); layout.Controls.Add(filterPanel, 0, 0);
            downloadTip.SetToolTip(filter, filter.GetItemText(filter.SelectedItem));

            table = new DataGridView {
                Name = "a6ParameterTable", Dock = DockStyle.Fill, BackgroundColor = Color.White,
                AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToOrderColumns = false,
                RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
                EditMode = DataGridViewEditMode.EditOnEnter,
                SelectionMode = DataGridViewSelectionMode.CellSelect, MultiSelect = false,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize
            };
            table.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            table.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            table.ColumnHeadersDefaultCellStyle.Font = new Font(Font.FontFamily, 8, FontStyle.Regular);
            table.RowTemplate.Height = 28;
            string[] columnNames = { "parameter", "range_from", "range_to", "default", "unit" };
            foreach (string key in columnNames)
                table.Columns.Add(new DataGridViewTextBoxColumn { Name = key, HeaderText = ui.T("A6Setup", key), ReadOnly = true, MinimumWidth = 40, SortMode = DataGridViewColumnSortMode.NotSortable });
            foreach (DataGridViewColumn column in table.Columns)
            {
                column.DefaultCellStyle.BackColor = column.DefaultCellStyle.SelectionBackColor = Color.WhiteSmoke;
                column.DefaultCellStyle.ForeColor = column.DefaultCellStyle.SelectionForeColor = Color.Black;
            }
            table.Columns[0].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
            for (int drive = 1; drive <= data.MaxDrives; drive++)
                table.Columns.Add(new DataGridViewTextBoxColumn { Name = "actualValue" + drive, HeaderText = ui.F("A6Setup", "drive", "drive", drive), ValueType = typeof(decimal), MinimumWidth = 48, SortMode = DataGridViewColumnSortMode.NotSortable });
            foreach (DataGridViewColumn column in table.Columns)
            {
                // Headers may wrap at spaces, but a translated word must still
                // fit intact. Narrow windows can scroll the remaining columns.
                int wordWidth = column.HeaderText.Split(new[] { ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries).Select(word => TextRenderer.MeasureText(word, table.ColumnHeadersDefaultCellStyle.Font).Width).DefaultIfEmpty(0).Max();
                column.MinimumWidth = Math.Max(column.MinimumWidth, wordWidth + 16);
            }
            Populate(data);
            table.CellValidating += ValidateCell;
            table.CellValueChanged += ValueChanged;
            table.CellEndEdit += (s, e) => { if (!reloading) { var row = table.Rows[e.RowIndex]; row.Cells[e.ColumnIndex].ErrorText = ReadErrorText(row, e.ColumnIndex); FitColumns(); QueueFilterRefresh(); } };
            table.CellClick += (s, e) => {
                if (e.RowIndex >= 0 && e.ColumnIndex >= 5 && table.CurrentCell == table.Rows[e.RowIndex].Cells[e.ColumnIndex] && !table.CurrentCell.ReadOnly) table.BeginEdit(true);
            };
            table.DataError += (s, e) => {
                e.ThrowException = false; e.Cancel = true;
                if (e.RowIndex >= 0 && e.ColumnIndex >= 5) table.Rows[e.RowIndex].Cells[e.ColumnIndex].ErrorText = RangeMessage(table.Rows[e.RowIndex]);
            };
            table.CellPainting += PaintCell;
            table.Paint += PaintSelectedDrive;
            table.Scroll += (s, e) => table.Invalidate();
            // Select from the pressed header before focus or capture can change on mouse-up.
            table.CellMouseDown += (s, e) => {
                if (!downloading && e.RowIndex == -1 && e.Button == MouseButtons.Left && e.ColumnIndex >= 5 && CommitEdit())
                    driveSelector.SelectedItem = e.ColumnIndex - 4;
            };
            layout.Controls.Add(table, 0, 1);
            FitColumns();

            var footer = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 8, 0, 0) };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footer.Controls.Add(new Label { Name = "editLegend", Text = ui.T("A6Setup", "legend"), AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 12, 0) }, 0, 0);
            var close = UiContext.Button(ui.T("A6Setup", "close"), Close); close.Name = "closeA6Setup"; close.CausesValidation = false;
            footer.Controls.Add(close, 1, 0); layout.Controls.Add(footer, 0, 2);
            CancelButton = close;
            filter.SelectedIndexChanged += FilterChanged;
            filter.SelectedIndexChanged += (s, e) => downloadTip.SetToolTip(filter, filter.GetItemText(filter.SelectedItem));
            changedOnly.CheckedChanged += FilterChanged;
            driveSelector.SelectedIndexChanged += (s, e) => { UpdateUploadAvailability(); table.Invalidate(); };
            FormClosing += (s, e) => { if (downloading) e.Cancel = true; else table.CancelEdit(); };
        }

        void Populate(A6SetupData data)
        {
            foreach (var pair in data.Parameters.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                A6SetupParameter parameter = pair.Value;
                long[] original = Enumerable.Range(1, data.MaxDrives).Select(drive => parameter.ActualValues[drive.ToString(CultureInfo.InvariantCulture)]).ToArray();
                object[] values = new object[5 + data.MaxDrives];
                values[0] = pair.Key; values[1] = DisplayValue(parameter, parameter.ValueRangeFrom); values[2] = DisplayValue(parameter, parameter.ValueRangeTo); values[3] = DisplayValue(parameter, parameter.Default); values[4] = DisplayUnit(parameter.Unit);
                for (int i = 0; i < original.Length; i++) values[5 + i] = DisplayValue(parameter, original[i]);
                var row = table.Rows[table.Rows.Add(values)];
                row.Tag = new RowState { Group = pair.Key.Substring(0, 3), Parameter = parameter, Original = original };
                row.Cells[0].ToolTipText = parameter.Name ?? "";
                for (int col = 5; col < table.Columns.Count; col++)
                {
                    row.Cells[col].ReadOnly = parameter.ReadOnly;
                    if (parameter.ReadOnly) row.Cells[col].ToolTipText = ui.T("A6Setup", "read_only");
                    StyleValue(row, col);
                    row.Cells[col].ErrorText = ReadErrorText(row, col);
                }
            }
        }

        void ValidateCatalogue(A6SetupData data)
        {
            if (data == null || data.MaxDrives != 7 || data.Parameters == null || data.Parameters.Count == 0 || data.ParameterCount != data.Parameters.Count)
                throw new InvalidDataException(ui.T("A6Setup", "invalid_file"));
            foreach (var pair in data.Parameters)
            {
                var p = pair.Value;
                if (!Regex.IsMatch(pair.Key, @"^C[0-9A-F]{2}\.[0-9A-F]{2}$") || p == null || !new[] { "I16", "U16", "I32", "U32" }.Contains(p.DataType) || p.Factor <= 0 || p.ValueRangeFrom > p.ValueRangeTo || p.Default < p.ValueRangeFrom || p.Default > p.ValueRangeTo || p.Unit == null || p.ActualValues == null || p.ActualValues.Count != 7 ||
                    Enumerable.Range(1, 7).Any(drive => !p.ActualValues.ContainsKey(drive.ToString(CultureInfo.InvariantCulture))))
                    throw new InvalidDataException(ui.T("A6Setup", "invalid_file"));
            }
        }

        string RangeMessage(DataGridViewRow row)
        {
            var p = ((RowState)row.Tag).Parameter;
            return ui.F("A6Setup", "invalid_value", "minimum", DisplayValue(p, p.ValueRangeFrom), "maximum", DisplayValue(p, p.ValueRangeTo));
        }

        static decimal DisplayValue(A6SetupParameter parameter, long raw) { return raw / (decimal)parameter.Factor; }

        string DisplayUnit(string unit)
        {
            string displayed = Regex.Replace(unit, @"^\s*\d+(?:[.,]\d+)?\s*", "");
            return displayed.Length == 0 ? ui.T("A6Setup", "unit_none") : displayed;
        }

        static long RawValue(DataGridViewRow row, int column)
        {
            return ((RowState)row.Tag).Parameter.ActualValues[(column - 4).ToString(CultureInfo.InvariantCulture)];
        }

        string ReadErrorText(DataGridViewRow row, int column)
        {
            if (column < 5) return "";
            var parameter = ((RowState)row.Tag).Parameter;
            A6ParameterReadError error;
            string drive = (column - 4).ToString(CultureInfo.InvariantCulture);
            if (parameter.ReadErrors == null || !parameter.ReadErrors.TryGetValue(drive, out error) || error == null) return "";
            return ui.F("A6Setup", "unavailable_value", "parameter", row.Cells[0].Value, "drive", drive, "error", ui.Message(error.Detail));
        }

        void ValidateCell(object sender, DataGridViewCellValidatingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 5) return;
            var row = table.Rows[e.RowIndex];
            long value;
            e.Cancel = !TryValue(row, e.FormattedValue, out value);
            row.Cells[e.ColumnIndex].ErrorText = e.Cancel ? RangeMessage(row) : ReadErrorText(row, e.ColumnIndex);
        }

        static bool TryValue(DataGridViewRow row, object formattedValue, out long value)
        {
            var p = ((RowState)row.Tag).Parameter;
            value = 0;
            decimal displayed;
            const NumberStyles style = NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite | NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
            if (!decimal.TryParse(Convert.ToString(formattedValue, CultureInfo.CurrentCulture), style, CultureInfo.CurrentCulture, out displayed) ||
                displayed < DisplayValue(p, p.ValueRangeFrom) || displayed > DisplayValue(p, p.ValueRangeTo)) return false;
            decimal raw = displayed * p.Factor;
            if (raw != decimal.Truncate(raw)) return false;
            value = (long)raw;
            return true;
        }

        void ValueChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (reloading || e.RowIndex < 0 || e.ColumnIndex < 5) return;
            var row = table.Rows[e.RowIndex]; var state = (RowState)row.Tag;
            if (state.Parameter.ReadOnly) return;
            long raw;
            if (!TryValue(row, row.Cells[e.ColumnIndex].Value, out raw)) return;
            state.Parameter.ActualValues[(e.ColumnIndex - 4).ToString(CultureInfo.InvariantCulture)] = raw;
            StyleValue(row, e.ColumnIndex); table.InvalidateCell(e.ColumnIndex, e.RowIndex);
            UpdateUploadAvailability();
            QueueFilterRefresh();
        }

        void StyleValue(DataGridViewRow row, int column)
        {
            var cell = row.Cells[column]; var p = ((RowState)row.Tag).Parameter;
            bool differs = RawValue(row, column) != p.Default;
            cell.Style.BackColor = cell.Style.SelectionBackColor = differs ? Color.Yellow : p.ReadOnly ? Color.WhiteSmoke : Color.White;
            cell.Style.ForeColor = cell.Style.SelectionForeColor = Color.Black;
        }

        void PaintSelectedDrive(object sender, PaintEventArgs e)
        {
            if (driveSelector.SelectedItem == null || table.Columns.Count < 12) return;
            int column = (int)driveSelector.SelectedItem + 4;
            Rectangle bounds = table.GetColumnDisplayRectangle(column, true);
            var horizontal = table.Controls.OfType<HScrollBar>().FirstOrDefault();
            var vertical = table.Controls.OfType<VScrollBar>().FirstOrDefault();
            var viewport = new Rectangle(1, 1, table.ClientSize.Width - 2 - (vertical != null && vertical.Visible ? vertical.Width : 0),
                table.ClientSize.Height - 2 - (horizontal != null && horizontal.Visible ? horizontal.Height : 0));
            bounds.Y = viewport.Y; bounds.Height = viewport.Height;
            bounds.Intersect(viewport);
            if (bounds.Width < 4 || bounds.Height < 4) return;
            using (var pen = new Pen(SystemColors.Highlight, 2))
                e.Graphics.DrawRectangle(pen, bounds.X + 1, bounds.Y + 1, bounds.Width - 3, bounds.Height - 3);
        }

        void PaintCell(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (reloading || e.RowIndex < 0 || e.ColumnIndex < 5) return;
            if (!IsEdited(table.Rows[e.RowIndex], e.ColumnIndex)) return;
            e.Paint(e.ClipBounds, DataGridViewPaintParts.All);
            var border = e.CellBounds; border.Inflate(-1, -1);
            using (var pen = new Pen(Color.Red, 2)) e.Graphics.DrawRectangle(pen, border.X, border.Y, border.Width - 1, border.Height - 1);
            e.Handled = true;
        }

        void FilterChanged(object sender, EventArgs e)
        {
            if (changingFilter) return;
            string group = filter.SelectedIndex == 0 ? "" : (string)filter.SelectedItem;
            if (!CommitEdit())
            {
                changingFilter = true;
                try { filter.SelectedIndex = selectedGroup.Length == 0 ? 0 : filter.Items.IndexOf(selectedGroup); changedOnly.Checked = selectedChangedOnly; }
                finally { changingFilter = false; }
                return;
            }
            table.CurrentCell = null;
            selectedGroup = group;
            selectedChangedOnly = changedOnly.Checked;
            ApplyFilters();
        }

        static bool IsEdited(DataGridViewRow row, int column)
        {
            // A reload can trigger a paint while Rows.Add is still preparing a
            // row and its loaded-value state has not been attached yet.
            var state = row.Tag as RowState;
            return state != null && !state.Parameter.ReadOnly && RawValue(row, column) != state.Original[column - 5];
        }

        bool MatchesFilters(DataGridViewRow row)
        {
            var state = (RowState)row.Tag;
            return (selectedGroup.Length == 0 || state.Group == selectedGroup) &&
                (!selectedChangedOnly || Enumerable.Range(5, 7).Any(column =>
                    RawValue(row, column) != state.Parameter.Default || IsEdited(row, column)));
        }

        void ApplyFilters()
        {
            if (table.CurrentCell != null && !MatchesFilters(table.CurrentRow))
            {
                // EditOnEnter may already have reopened an unchanged editor.
                // Cancel that empty edit before hiding the committed row, but
                // preserve any new input that the user has started typing.
                if (table.IsCurrentCellInEditMode)
                {
                    if (table.IsCurrentCellDirty) return;
                    table.CancelEdit();
                }
                table.CurrentCell = null;
            }
            foreach (DataGridViewRow row in table.Rows) row.Visible = MatchesFilters(row);
            FitColumns();
        }

        void QueueFilterRefresh()
        {
            if (!selectedChangedOnly || reloading || filterRefreshPending || !IsHandleCreated || IsDisposed) return;
            filterRefreshPending = true;
            BeginInvoke((Action)(() => {
                filterRefreshPending = false;
                if (!IsDisposed && !reloading && !downloading) ApplyFilters();
            }));
        }

        void FitColumns()
        {
            // Fit the visible group's values and headers instead of stretching
            // every column across the window. Refit after edits for larger values.
            table.AutoResizeColumns(DataGridViewAutoSizeColumnsMode.AllCells);
        }

        void UpdateUploadAvailability()
        {
            int drive = driveSelector.SelectedItem == null ? 0 : (int)driveSelector.SelectedItem;
            upload.Enabled = !downloading && !reloading && drive != 0 && table.Rows.Cast<DataGridViewRow>().Any(row => IsEdited(row, drive + 4));
        }

        static Bitmap TransferImage(bool uploading)
        {
            var image = new Bitmap(20, 20);
            using (var graphics = Graphics.FromImage(image))
            using (var pen = new Pen(SystemColors.ControlText, 2))
            {
                graphics.DrawLine(pen, 10, uploading ? 13 : 2, 10, uploading ? 3 : 12);
                graphics.DrawLines(pen, uploading ? new[] { new Point(5, 7), new Point(10, 2), new Point(15, 7) } : new[] { new Point(5, 8), new Point(10, 13), new Point(15, 8) });
                graphics.DrawLines(pen, new[] { new Point(3, 13), new Point(3, 17), new Point(17, 17), new Point(17, 13) });
            }
            return image;
        }

        async System.Threading.Tasks.Task TransferParameters(bool uploading)
        {
            if (downloading || !CommitEdit()) return;
            int drive = (int)driveSelector.SelectedItem;
            A6ParameterValue[] edited = null;
            if (uploading)
            {
                edited = table.Rows.Cast<DataGridViewRow>().Where(row => IsEdited(row, drive + 4)).Select(row => {
                    string key = (string)row.Cells[0].Value;
                    return new A6ParameterValue {
                        Address = int.Parse(key.Substring(1, 2) + key.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                        Value = RawValue(row, drive + 4), Is32Bit = ((RowState)row.Tag).Parameter.DataType.EndsWith("32", StringComparison.Ordinal)
                    };
                }).ToArray();
                if (edited.Length == 0) { UpdateUploadAvailability(); return; }
            }
            downloading = true; layout.Enabled = false; UseWaitCursor = true; Cursor = Cursors.WaitCursor;
            UpdateUploadAvailability();
            Exception failure = null;
            Reply completed = null;
            try
            {
                var reply = await ui.Call(new Request {
                    Operation = uploading ? "a6.parameters.upload" : "a6.parameters.download", ParameterGroup = selectedGroup.Length == 0 ? "ALL" : selectedGroup,
                    Drive = drive, Parameters = edited
                }, 600000);
                if (reply.Message != "finished") throw new InvalidOperationException(ui.T("A6Setup", "invalid_completion"));
                ReloadParameters(uploading ? drive : 0);
                completed = reply;
            }
            catch (Exception error) { failure = error; }
            finally
            {
                downloading = false; layout.Enabled = true; UseWaitCursor = false; Cursor = Cursors.Default;
                UpdateUploadAvailability();
            }
            ApplyFilters();
            if (failure != null && !IsDisposed)
                ui.ShowMessage(this, ui.F("A6Setup", uploading ? "upload_failed" : "download_failed", "error", ui.Message(failure.Message)), ui.T("A6Setup", "title"));
            else if (!IsDisposed && completed != null && completed.SkippedParameters != null && completed.SkippedParameters.Length > 0)
                ui.ShowMessage(this, ui.F("A6Setup", "download_partial", "read", completed.ParametersRead, "drive", driveSelector.SelectedItem, "skipped", completed.SkippedParameters.Length,
                    "parameters", string.Join(ui.T("Formats", "list_separator"), completed.SkippedParameters.Take(20))), ui.T("A6Setup", "title"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        void ReloadParameters(int uploadedDrive = 0)
        {
            var data = Json.Read<A6SetupData>(A6ParameterFiles.EnsureLocal(ui.Config.Root));
            ValidateCatalogue(data);
            // Upload acknowledges one drive. Keep pending edits on other drives
            // while taking the newly saved catalogue as the comparison baseline.
            var pending = new Dictionary<string, Dictionary<int, long>>();
            if (uploadedDrive != 0)
                foreach (DataGridViewRow row in table.Rows)
                {
                    var values = new Dictionary<int, long>();
                    for (int drive = 1; drive <= 7; drive++)
                        if (drive != uploadedDrive && IsEdited(row, drive + 4)) values.Add(drive, RawValue(row, drive + 4));
                    if (values.Count > 0) pending.Add((string)row.Cells[0].Value, values);
                }
            reloading = true;
            table.SuspendLayout();
            try
            {
                table.CancelEdit(); table.CurrentCell = null; table.Rows.Clear();
                Populate(data);
                foreach (DataGridViewRow row in table.Rows)
                {
                    Dictionary<int, long> values;
                    if (!pending.TryGetValue((string)row.Cells[0].Value, out values)) continue;
                    var parameter = ((RowState)row.Tag).Parameter;
                    foreach (var value in values)
                    {
                        parameter.ActualValues[value.Key.ToString(CultureInfo.InvariantCulture)] = value.Value;
                        row.Cells[value.Key + 4].Value = DisplayValue(parameter, value.Value);
                        StyleValue(row, value.Key + 4);
                    }
                }
            }
            finally { reloading = false; table.ResumeLayout(); }
            ApplyFilters();
            UpdateUploadAvailability();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                downloadTip.Dispose();
                if (download != null && download.Image != null) download.Image.Dispose();
                if (upload != null && upload.Image != null) upload.Image.Dispose();
            }
            base.Dispose(disposing);
        }

        bool CommitEdit()
        {
            // EndEdit alone does not raise CellValidating. Validate explicitly
            // before a filter change commits the active text editor.
            if (table.IsCurrentCellInEditMode && table.CurrentCell != null && table.CurrentCell.ColumnIndex >= 5)
            {
                long value;
                if (!TryValue(table.CurrentRow, table.EditingControl.Text, out value))
                {
                    table.CurrentCell.ErrorText = RangeMessage(table.CurrentRow);
                    return false;
                }
            }
            return table.EndEdit();
        }
    }
}
