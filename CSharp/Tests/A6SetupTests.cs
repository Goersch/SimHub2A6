using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using SimHub2SimRig.HMI;
using SimHub2SimRig.Com;
using SimHub2SimRig.Shared;

namespace SimHub2SimRig.Tests
{
    public static partial class TestProgram
    {
        [DllImport("user32.dll", EntryPoint = "SendMessageW")]
        static extern IntPtr A6SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        static void A6SetupEditing()
        {
            WithRestoredSynchronizationContext(A6SetupEditingCore);
            WithRestoredSynchronizationContext(A6ChangedFilter);
            WithRestoredSynchronizationContext(A6ScaledValues);
            WithRestoredSynchronizationContext(A6DriveColumnSelection);
        }

        static void A6ChangedFilter()
        {
            string isolated = PrepareA6(), path = Path.Combine(isolated, "INI", "A6.json");
            var document = Json.Read<Dictionary<string, object>>(path);
            var parameters = (Dictionary<string, object>)document["parameters"];
            var firstValues = (Dictionary<string, object>)((Dictionary<string, object>)parameters["C01.20"])["actualValues"];
            var secondValues = (Dictionary<string, object>)((Dictionary<string, object>)parameters["C00.00"])["actualValues"];
            firstValues["7"] = 10; secondValues["2"] = 1;
            Json.Save(path, document);
            var ui = new UiContext(isolated);
            using (var form = new A6SetupForm(ui))
            {
                form.Show(); Application.DoEvents();
                var grid = Descendants(form).OfType<DataGridView>().Single();
                var group = Descendants(form).OfType<ComboBox>().Single(control => control.Name == "parameterGroupFilter");
                var changed = Descendants(form).OfType<CheckBox>().Single(control => control.Name == "editedChangedOnlyFilter");
                var driveSelector = Descendants(form).OfType<ComboBox>().Single(control => control.Name == "downloadDriveSelector");
                var upload = Descendants(form).OfType<Button>().Single(control => control.Name == "uploadParameters");
                Func<string[]> visible = () => grid.Rows.Cast<DataGridViewRow>().Where(row => row.Visible).Select(row => (string)row.Cells[0].Value).ToArray();
                Func<string, DataGridViewRow> rowFor = code => grid.Rows.Cast<DataGridViewRow>().Single(row => (string)row.Cells[0].Value == code);
                Action<string, int, string> edit = (code, drive, text) => {
                    grid.CurrentCell = rowFor(code).Cells["actualValue" + drive]; grid.BeginEdit(true);
                    ((DataGridViewTextBoxEditingControl)grid.EditingControl).Text = text;
                    Check((bool)typeof(A6SetupForm).GetMethod("CommitEdit", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(form, null), "Changed-filter test commits an in-range value");
                    Application.DoEvents();
                };
                Check(!changed.Checked && visible().Length == Json.Read<A6SetupData>(path).ParameterCount, "Changed-only filtering is off by default");
                changed.Checked = true;
                Check(visible().SequenceEqual(new[] { "C00.00", "C01.20" }), "Non-default values on any of the seven drives include their parameter row");
                driveSelector.SelectedItem = 7;
                Check(!upload.Enabled, "Downloaded non-default readings without edits do not enable upload");
                group.SelectedItem = "C01";
                Check(visible().SequenceEqual(new[] { "C01.20" }), "Group and changed-only filters are combined");
                group.SelectedItem = "C02";
                Equal(0, visible().Length, "A group without differences shows no rows");
                group.SelectedIndex = 0;
                edit("C01.20", 7, "0");
                Check(upload.Enabled, "Changing a loaded non-default reading to Default enables upload for that drive");
                Equal(Color.White, rowFor("C01.20").Cells["actualValue7"].Style.BackColor, "Restored default has no yellow background");
                Check(rowFor("C01.20").Visible, "A red-only change remains visible even when the value equals Default");
                edit("C01.20", 7, "1");
                Check(!upload.Enabled, "Reverting to the original non-default reading disables upload");
                Check(rowFor("C01.20").Visible, "A non-default value remains visible after reverting its edit");
                changed.Checked = false;
                edit("C01.21", 1, "33");
                changed.Checked = true;
                Equal(3, visible().Length, "A new edited value appears alongside existing non-default rows");
                edit("C01.21", 1, "0");
                Check(!rowFor("C01.21").Visible && visible().Length == 2, "Reverting to the unchanged default removes the row after commit");
                changed.Checked = false;
                grid.CurrentCell = rowFor("C01.21").Cells["actualValue1"]; grid.BeginEdit(true);
                ((DataGridViewTextBoxEditingControl)grid.EditingControl).Text = "1281";
                changed.Checked = true;
                Check(!changed.Checked, "Invalid input cannot be committed by toggling the changed-only filter");
                grid.CancelEdit();
                edit("C00.00", 2, "0");
                edit("C01.20", 7, "0");
                changed.Checked = true;
                Equal(2, visible().Length, "Both parameters changed from loaded non-default values stay visible at Default");
                changed.Checked = false;
                Equal(Json.Read<A6SetupData>(path).ParameterCount, visible().Length, "Unchecking restores all parameters without losing edits");
                form.Close();
            }
        }

        static void WithRestoredSynchronizationContext(Action action)
        {
            var previous = System.Threading.SynchronizationContext.Current;
            try { action(); }
            finally { System.Threading.SynchronizationContext.SetSynchronizationContext(previous); }
        }

        static void A6SetupEditingCore()
        {
            string isolated = PrepareA6(), path = Path.Combine(isolated, "INI", "A6.json");
            string original = File.ReadAllText(path);
            var ui = new UiContext(isolated, "SimHub2SimRig.A6Test." + Guid.NewGuid().ToString("N"));
            using (var main = new MainForm(ui))
            {
                var files = main.MainMenuStrip.Items.OfType<ToolStripMenuItem>().Single(item => item.Name == "fileMenu");
                Check(!files.DropDownItems.OfType<ToolStripMenuItem>().Single(item => item.Name == "a6SetupMenu").Enabled, "A6 setup starts disabled until Com responds");

            }
            using (var form = new A6SetupForm(ui))
            {
                form.Show(); Application.DoEvents();
                var grid = Descendants(form).OfType<DataGridView>().Single(control => control.Name == "a6ParameterTable");
                var filter = Descendants(form).OfType<ComboBox>().Single(control => control.Name == "parameterGroupFilter");
                var driveSelector = Descendants(form).OfType<ComboBox>().Single(control => control.Name == "downloadDriveSelector");
                var upload = Descendants(form).OfType<Button>().Single(control => control.Name == "uploadParameters");
                var download = Descendants(form).OfType<Button>().Single(control => control.Name == "downloadParameters");
                var changed = Descendants(form).OfType<CheckBox>().Single(control => control.Name == "editedChangedOnlyFilter");
                Check(!upload.Enabled && upload.Image != null && upload.Text.Length == 0, "Upload starts disabled and uses an icon without visible text");
                Check(filter.Parent.Controls.GetChildIndex(changed) == filter.Parent.Controls.GetChildIndex(filter) + 1, "Changed-only checkbox immediately follows the group combo");
                Check(download.Parent.Controls.GetChildIndex(upload) == download.Parent.Controls.GetChildIndex(download) + 1, "Upload immediately follows Download");
                Check(filter.Width < driveSelector.Width, "Six-character group selector is compact");
                Equal(Json.Read<A6SetupData>(path).ParameterCount, grid.Rows.Count, "All catalogue parameters are displayed");
                Equal(12, grid.Columns.Count, "Table has five metadata columns and seven drive columns, without names");
                Check(grid.Columns.Cast<DataGridViewColumn>().Take(5).All(column => column.ReadOnly), "Metadata is read-only");
                Check(grid.Columns.Cast<DataGridViewColumn>().Skip(5).All(column => !column.ReadOnly), "Only the seven drive columns are editable");
                Check(grid.ColumnHeadersDefaultCellStyle.Font.Size < grid.Font.Size, "Headers are smaller than the table values");
                Equal("from", grid.Columns["range_from"].HeaderText, "Lower bound has a compact header");
                Equal("to", grid.Columns["range_to"].HeaderText, "Upper bound has a compact header");
                for (int drive = 1; drive <= 7; drive++)
                    Equal(drive.ToString(), grid.Columns["actualValue" + drive].HeaderText, "Drive headers show only their number");
                Check(grid.Columns.Cast<DataGridViewColumn>().Take(5).All(column => column.DefaultCellStyle.BackColor == Color.WhiteSmoke && column.DefaultCellStyle.SelectionBackColor == Color.WhiteSmoke), "Read-only metadata stays light gray even when selected");
                Equal(Json.Read<A6SetupData>(path).Parameters.Keys.Select(key => key.Substring(0, 3)).Distinct().Count() + 1, filter.Items.Count, "All filter plus every catalogue group");
                Func<string, DataGridViewRow> rowFor = code => grid.Rows.Cast<DataGridViewRow>().Single(row => (string)row.Cells[0].Value == code);
                Func<DataGridViewCell, string, bool> edit = (cell, text) => {
                    grid.CurrentCell = cell;
                    Check(grid.BeginEdit(true), "Drive cell enters edit mode");
                    ((DataGridViewTextBoxEditingControl)grid.EditingControl).Text = text;
                    bool accepted = (bool)typeof(A6SetupForm).GetMethod("CommitEdit", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(form, null);
                    Application.DoEvents(); return accepted;
                };
                var target = rowFor("C01.20"); var first = target.Cells["actualValue1"];
                Check(grid.ShowCellToolTips, "Parameter-name hints are enabled");
                Equal(Json.Read<A6SetupData>(path).Parameters["C01.20"].Name, target.Cells[0].ToolTipText, "Parameter cell hint displays its name from A6.json");
                filter.SelectedItem = "C01";
                Equal(57, grid.Rows.Cast<DataGridViewRow>().Count(row => row.Visible), "Group filter shows precisely C01");
                Check(grid.Columns.Cast<DataGridViewColumn>().Sum(column => column.Width) < 950, "Short C01 values use compact columns instead of stretching to window width");
                grid.CurrentCell = target.Cells[0]; grid.FirstDisplayedScrollingRowIndex = target.Index;
                Application.DoEvents();
                Action clickValue = () => {
                    Rectangle bounds = grid.GetCellDisplayRectangle(first.ColumnIndex, first.RowIndex, false);
                    var point = new IntPtr((bounds.Left + 5) | ((bounds.Top + bounds.Height / 2) << 16));
                    A6SendMessage(grid.Handle, 0x0201, new IntPtr(1), point);
                    A6SendMessage(grid.Handle, 0x0202, IntPtr.Zero, point);
                    Application.DoEvents();
                };
                clickValue();
                Check(grid.IsCurrentCellInEditMode && grid.EditingControl != null, "One click in the empty part of a drive cell starts editing");
                grid.CancelEdit();
                clickValue();
                Check(grid.IsCurrentCellInEditMode, "One click also reopens editing in the already selected cell");
                grid.CancelEdit();
                Check(edit(first, "123"), "In-range integer is accepted");
                Check(upload.Enabled, "A committed edit enables upload for the selected drive");
                driveSelector.SelectedItem = 2;
                Check(!upload.Enabled, "Selecting an unchanged drive disables upload");
                driveSelector.SelectedItem = 1;
                Check(upload.Enabled, "Selecting the edited drive enables upload again");
                filter.SelectedItem = "C02";
                Check(upload.Enabled, "Edits outside the visible group still enable upload for their drive");
                filter.SelectedItem = "C01";
                Check(edit(first, "0"), "An edit can be reverted to the original value");
                Check(!upload.Enabled, "Reverting the drive's final edit disables upload");
                Check(edit(first, "123"), "A new edit re-enables upload");
                Equal(123L, Convert.ToInt64(first.Value), "Accepted edit updates the drive value");
                Equal(Color.Yellow, first.Style.BackColor, "Value differing from Default is yellow");
                Equal(Color.Yellow, first.Style.SelectionBackColor, "Yellow remains visible on selected cells");
                Equal(0L, Convert.ToInt64(target.Cells["actualValue2"].Value), "Editing drive 1 does not change drive 2");
                foreach (string invalid in new[] { "1281", "-1", "1.55", "hello", "", "9223372036854775808" })
                {
                    Check(!edit(first, invalid), "Invalid or out-of-range value is rejected: " + invalid);
                    Check(first.ErrorText.Length > 0, "Rejected input has a validation message");
                    grid.CancelEdit(); Application.DoEvents();
                    Equal(123L, Convert.ToInt64(first.Value), "Rejected input preserves last accepted value");
                }
                grid.CurrentCell = first;
                Check(grid.BeginEdit(true), "Begin editing before changing filter");
                ((DataGridViewTextBoxEditingControl)grid.EditingControl).Text = "1281";
                filter.SelectedItem = "C00";
                Equal("C01", (string)filter.SelectedItem, "Filtering cannot bypass a failed edit validation");
                grid.CancelEdit();
                filter.SelectedItem = "C00";
                Check(edit(rowFor("C00.02").Cells["actualValue7"], "4294967295"), "Unsigned 32-bit upper bound is editable without overflow");
                filter.SelectedItem = "C06";
                Check(edit(rowFor("C06.0A").Cells["actualValue1"], "-2147483647"), "Signed negative values are editable");
                filter.SelectedItem = "C01";
                Equal(123L, Convert.ToInt64(first.Value), "Changes survive switching groups");
                grid.CurrentCell = first; grid.FirstDisplayedScrollingRowIndex = target.Index;
                grid.EndEdit();
                grid.CurrentCell = target.Cells[0];
                Application.DoEvents();
                using (var bitmap = new Bitmap(grid.Width, grid.Height))
                {
                    grid.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                    Rectangle bounds = grid.GetCellDisplayRectangle(first.ColumnIndex, first.RowIndex, false);
                    Check(Enumerable.Range(bounds.Left + 3, bounds.Width - 6).Any(x => bitmap.GetPixel(x, bounds.Bottom - 3).R > 220 && bitmap.GetPixel(x, bounds.Bottom - 3).G < 50), "Edited value paints a red border");
                }
                string screenshots = Path.Combine(root, "CSharp", "Tests", "screenshots"); Directory.CreateDirectory(screenshots);
                using (var bitmap = new Bitmap(form.Width, form.Height))
                {
                    form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                    bitmap.Save(Path.Combine(screenshots, "a6-setup.png"));
                }
                Check(edit(first, "0"), "Original value can be restored");
                Equal(Color.White, first.Style.BackColor, "Default value is not yellow");
                filter.SelectedIndex = 0;
                Equal(Json.Read<A6SetupData>(path).ParameterCount, grid.Rows.Cast<DataGridViewRow>().Count(row => row.Visible), "All filter restores every parameter");
                form.Close();
            }
            Equal(original, File.ReadAllText(path), "Dialog never writes A6.json");
            using (var reopened = new A6SetupForm(ui))
            {
                var grid = Descendants(reopened).OfType<DataGridView>().Single();
                Equal(10000L, Convert.ToInt64(grid.Rows.Cast<DataGridViewRow>().Single(row => (string)row.Cells[0].Value == "C00.02").Cells["actualValue7"].Value), "Reopening loads the file rather than unsaved edits");
            }
            File.WriteAllText(path, "{}");
            Throws<InvalidDataException>(() => { using (var invalid = new A6SetupForm(ui)) { } }, "Malformed catalogue gets a controlled error");
        }

        static void A6SetupLanguage()
        {
            WithRestoredSynchronizationContext(A6SetupLanguageCore);
        }

        static void A6SetupLanguageCore()
        {
            string isolated = PrepareA6(), path = Path.Combine(isolated, "INI", "A6.json");
            string languagePath = Path.Combine(isolated, "INI", "Language.ini");
            string languageText = File.ReadAllText(languagePath);
            Action<string, string, string> change = (section, key, value) => {
                string pattern = @"(?ms)(^\[" + Regex.Escape(section) + @"\]\r?\n)(.*?)(?=^\[|\z)";
                languageText = Regex.Replace(languageText, pattern, match => match.Groups[1].Value + Regex.Replace(match.Groups[2].Value, @"(?m)^" + Regex.Escape(key) + @"\s*=.*$", key + " = " + value));
            };
            change("Menus", "a6_setup", "Servoantriebe A6 parametrieren");
            change("A6Setup", "title", "Einstellungen der sieben A6-Servoantriebe");
            change("A6Setup", "filter", "Angezeigte Parametergruppe der Servoantriebe");
            change("A6Setup", "filter_all", "Alle Parametergruppen der Servoantriebe");
            change("A6Setup", "changed_only", "Nur bearbeitete oder vom Vorgabewert abweichende Parameter anzeigen");
            change("A6Setup", "parameter", "Parameterkennung");
            change("A6Setup", "range_from", "Kleinster zulaessiger Parameterwert");
            change("A6Setup", "range_to", "Groesster zulaessiger Parameterwert");
            change("A6Setup", "default", "Voreingestellter Parameterwert");
            change("A6Setup", "unit", "Parametereinheit");
            change("A6Setup", "drive", "Ist-Wert A6-Antrieb {drive}");
            change("A6Setup", "close", "Parameterdialog schliessen");
            change("A6Setup", "legend", "Gelb kennzeichnet eine Abweichung vom voreingestellten Parameterwert. Ein roter Rahmen kennzeichnet Aenderungen seit dem Oeffnen. Die Aenderungen werden noch nicht gespeichert.");
            change("A6Setup", "invalid_value", "Bitte eine ganze Zahl zwischen {minimum} und {maximum} eingeben.");
            change("A6Setup", "invalid_file", "Der A6-Parameterkatalog enthaelt ungueltige Angaben.");
            change("A6Setup", "read_only", "Dieser Parameter ist schreibgeschuetzt.");
            change("A6Setup", "unit_none", "Ohne Einheit");
            change("MessageTexts", "a6_parameter_read_only", "Parameter {parameter} ist schreibgeschuetzt.");
            change("A6Setup", "load_failed", "Der A6-Parameterdialog konnte nicht geladen werden: {error}");
            change("A6Setup", "selected_drive", "Ausgewaehlter A6-Servoantrieb");
            change("A6Setup", "download", "Parameter der ausgewaehlten Antriebsgruppe vom A6-Servoantrieb herunterladen");
            change("A6Setup", "upload", "Bearbeitete Parameter zum ausgewaehlten A6-Servoantrieb uebertragen");
            change("A6Setup", "download_failed", "Herunterladen der Antriebsparameter fehlgeschlagen: {error}");
            change("A6Setup", "close_failed", "Die A6-Einstellungen konnten in Com nicht freigegeben werden: {error}");
            change("A6Setup", "invalid_completion", "Com hat das Herunterladen der Antriebsparameter nicht bestaetigt.");
            change("A6Setup", "unavailable_value", "Parameter {parameter} von Antrieb {drive} konnte nicht gelesen werden; der bisherige Wert bleibt erhalten.\\n{error}");
            change("A6Setup", "download_partial", "Antrieb {drive}: {read} Parameter gelesen, {skipped} Parameter ausgelassen. Die bisherigen Werte bleiben erhalten.\\nBetroffene Parameter (hoechstens 20): {parameters}\\nDie Einzelheiten stehen an den betroffenen Zellen und in A6.json.");
            change("MessageTexts", "modbus_response", "Antwort von {port}, Antrieb {axis}, angeforderter Antrieb {requested_axis}, Register {register}: {error}");
            change("MessageTexts", "modbus_exception", "Modbus-Fehler {code} bei Funktion {function}");
            var diagnostics = new Dictionary<string, string[]> {
                { "a6_session_required", new[] { "A6 setup requires an HMI session", "Die A6-Einstellungen benoetigen eine HMI-Sitzung" } },
                { "a6_setup_open", new[] { "A6 setup is open", "Die A6-Einstellungen sind geoeffnet" } },
                { "a6_setup_required", new[] { "Open A6 setup first", "Zuerst die A6-Einstellungen oeffnen" } },
                { "invalid_a6_catalogue", new[] { "Invalid A6 parameter catalogue", "Ungueltiger A6-Parameterkatalog" } },
                { "invalid_a6_group", new[] { "Invalid A6 parameter group", "Ungueltige A6-Parametergruppe" } },
                { "a6_parameter_download", new[] { "Parameter download", "Antriebsparameter werden heruntergeladen" } }
            };
            foreach (var diagnostic in diagnostics) change("MessageTexts", diagnostic.Key, diagnostic.Value[1]);
            File.WriteAllText(languagePath, languageText);
            var document = Json.Read<Dictionary<string, object>>(path);
            var parameters = (Dictionary<string, object>)document["parameters"];
            // This phrase has a translated activity rule in this fixture. A manual's
            // parameter name is external catalogue data and must stay verbatim.
            ((Dictionary<string, object>)parameters["C01.20"])["name"] = "Parameter download";
            ((Dictionary<string, object>)parameters["C00.00"])["unit"] = "0.01";
            ((Dictionary<string, object>)parameters["C06.17"])["readErrors"] = new Dictionary<string, object> {
                { "3", new Dictionary<string, object> {
                    { "exceptionCode", 2 }, { "detail", "Modbus response on COM7, axis 3, requested axis 3, register 0x0617: Modbus exception 0x02 (function 0x03)" },
                    { "attemptedAtUtc", "2026-12-15T17:00:00.0000000Z" }
                } }
            };
            Json.Save(path, document);
            var ui = new UiContext(isolated, "SimHub2SimRig.A6LanguageTest." + Guid.NewGuid().ToString("N"));
            foreach (var diagnostic in diagnostics)
                Equal(diagnostic.Value[1], ui.Message(diagnostic.Value[0]), "New backend diagnostic is translated at presentation: " + diagnostic.Key);
            Equal("System.IO.InvalidDataException: Ungueltiger A6-Parameterkatalog", ui.Message("System.IO.InvalidDataException: Invalid A6 parameter catalogue"), "Backend exception type retains the localized parameter diagnostic");
            using (var main = new MainForm(ui))
            {
                var files = main.MainMenuStrip.Items.OfType<ToolStripMenuItem>().Single(item => item.Name == "fileMenu");
                Equal(ui.T("Menus", "a6_setup"), files.DropDownItems.OfType<ToolStripMenuItem>().Single(item => item.Name == "a6SetupMenu").Text, "A6 menu wording comes from Language.ini");
                using (var engine = new Engine(new Configuration(isolated), true, bus => new VirtualWire(bus.Axes)))
                {
                    var status = engine.Snapshot(); status.Activity = "Parameter download"; status.Messages = new string[0];
                    main.UpdateStatus(status);
                    var history = Descendants(main).OfType<DataGridView>().Single(control => control.Name == "statusHistory");
                    Check(history.Rows.Cast<DataGridViewRow>().Any(row => Convert.ToString(row.Cells["message"].Value).Contains("Antriebsparameter werden heruntergeladen")), "Live download activity is translated in the HMI status history");
                }
            }
            using (var form = new A6SetupForm(ui))
            {
                form.Show(); Application.DoEvents();
                Equal(ui.T("A6Setup", "title"), form.Text, "A6 window title follows changed language entry");
                var grid = Descendants(form).OfType<DataGridView>().Single(control => control.Name == "a6ParameterTable");
                var filter = Descendants(form).OfType<ComboBox>().Single(control => control.Name == "parameterGroupFilter");
                Equal(ui.T("A6Setup", "filter_all"), (string)filter.Items[0], "All filter follows changed language entry");
                Equal("Ohne Einheit", grid.Rows.Cast<DataGridViewRow>().Single(row => (string)row.Cells[0].Value == "C00.00").Cells["unit"].Value, "Dimensionless unit placeholder follows the modified Language.ini entry");
                Equal("Dieser Parameter ist schreibgeschuetzt.", grid.Rows.Cast<DataGridViewRow>().Single(row => (string)row.Cells[0].Value == "C1B.12").Cells["actualValue1"].ToolTipText, "Read-only tooltip follows the modified Language.ini entry");
                Equal("Parameter C1B.12 ist schreibgeschuetzt.", ui.Message("A6 parameter is read-only: C1B.12"), "Read-only backend diagnostic is translated while preserving the parameter identifier");
                Equal("Parameter download", grid.Rows.Cast<DataGridViewRow>().Single(row => (string)row.Cells[0].Value == "C01.20").Cells[0].ToolTipText, "Changed catalogue name appears verbatim even when it matches a translated activity phrase");
                var changedOnly = Descendants(form).OfType<CheckBox>().Single(control => control.Name == "editedChangedOnlyFilter");
                Equal(ui.T("A6Setup", "changed_only"), changedOnly.Text, "Changed-only checkbox label follows the changed Language.ini entry");
                foreach (string key in new[] { "parameter", "range_from", "range_to", "default", "unit" })
                    Equal(ui.T("A6Setup", key), grid.Columns[key].HeaderText, "A6 metadata header is configurable: " + key);
                for (int drive = 1; drive <= 7; drive++)
                    Equal("Ist-Wert A6-Antrieb " + drive, grid.Columns["actualValue" + drive].HeaderText, "Drive header binds the translated named placeholder");
                Equal(ui.T("A6Setup", "filter"), Descendants(form).Single(control => control.Name == "parameterGroupLabel").Text, "Filter label is configurable");
                Equal(ui.T("A6Setup", "legend"), Descendants(form).Single(control => control.Name == "editLegend").Text, "Highlight legend is configurable");
                Equal(ui.T("A6Setup", "close"), Descendants(form).Single(control => control.Name == "closeA6Setup").Text, "Close button is configurable");
                Equal(ui.T("A6Setup", "selected_drive"), Descendants(form).Single(control => control.Name == "driveSelectorLabel").Text, "Drive selector label is configurable");
                var download = Descendants(form).OfType<Button>().Single(control => control.Name == "downloadParameters");
                Equal(ui.T("A6Setup", "download"), download.AccessibleName, "Icon-only download button has a translated accessible name");
                var downloadTip = (ToolTip)typeof(A6SetupForm).GetField("downloadTip", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                Equal(ui.T("A6Setup", "download"), downloadTip.GetToolTip(download), "Download tooltip follows the changed Language.ini entry");
                Check(download.Text.Length == 0 && download.Image != null, "Translation preserves the icon-only download button");
                var upload = Descendants(form).OfType<Button>().Single(control => control.Name == "uploadParameters");
                Equal(ui.T("A6Setup", "upload"), upload.AccessibleName, "Icon-only upload button has a translated accessible name");
                Equal(ui.T("A6Setup", "upload"), downloadTip.GetToolTip(upload), "Upload tooltip follows the changed Language.ini entry");
                Check(upload.Text.Length == 0 && upload.Image != null, "Translation preserves the icon-only upload button");
                filter.SelectedItem = "C06";
                var unavailableRow = grid.Rows.Cast<DataGridViewRow>().Single(row => (string)row.Cells[0].Value == "C06.17");
                var unavailableCell = unavailableRow.Cells["actualValue3"];
                string readError = "Parameter C06.17 von Antrieb 3 konnte nicht gelesen werden; der bisherige Wert bleibt erhalten.\nAntwort von COM7, Antrieb 3, angeforderter Antrieb 3, Register 0x0617: Modbus-Fehler 0x02 bei Funktion 0x03";
                Equal(readError, unavailableCell.ErrorText, "Persisted cell read error translates the wrapper and nested Modbus diagnostic while preserving identifiers");
                Equal("", unavailableRow.Cells["actualValue2"].ErrorText, "Unavailable read indication applies only to the affected drive");
                grid.CurrentCell = unavailableCell; grid.BeginEdit(true);
                ((DataGridViewTextBoxEditingControl)grid.EditingControl).Text = (140m / 100).ToString(System.Globalization.CultureInfo.CurrentCulture);
                Check((bool)typeof(A6SetupForm).GetMethod("CommitEdit", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(form, null), "Affected cell still accepts a valid manual edit");
                Equal(readError, unavailableCell.ErrorText, "Valid manual edit retains the translated persisted read error");
                grid.BeginEdit(true); grid.CancelEdit();
                Equal(readError, unavailableCell.ErrorText, "Canceling manual editing retains the translated persisted read error");
                filter.SelectedItem = "C01";
                var cell = grid.Rows.Cast<DataGridViewRow>().Single(row => (string)row.Cells[0].Value == "C01.20").Cells["actualValue1"];
                grid.CurrentCell = cell; Check(grid.BeginEdit(true), "Translated table remains editable");
                ((DataGridViewTextBoxEditingControl)grid.EditingControl).Text = "1281";
                Check(!(bool)typeof(A6SetupForm).GetMethod("CommitEdit", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(form, null), "Translated validation rejects the out-of-range value");
                Equal("Bitte eine ganze Zahl zwischen 0 und 128 eingeben.", cell.ErrorText, "Validation renders the translated message with scaled bounds");
                grid.CancelEdit(); filter.SelectedIndex = 0;
                string screenshots = Path.Combine(root, "CSharp", "Tests", "screenshots"); Directory.CreateDirectory(screenshots);
                foreach (bool minimum in new[] { false, true })
                {
                    if (minimum) form.Size = form.MinimumSize;
                    Application.DoEvents();
                    var legend = Descendants(form).Single(control => control.Name == "editLegend");
                    var close = Descendants(form).Single(control => control.Name == "closeA6Setup");
                    Check(legend.Height >= legend.GetPreferredSize(new Size(legend.Width, 0)).Height, "Long translated legend wraps without vertical clipping");
                    Check(close.Width >= close.GetPreferredSize(Size.Empty).Width, "Long translated close button fits");
                    Check(filter.DropDownWidth >= TextRenderer.MeasureText((string)filter.Items[0], filter.Font).Width + SystemInformation.VerticalScrollBarWidth, "Long translated filter choices fit in the expanded dropdown");
                    Equal((string)filter.Items[0], downloadTip.GetToolTip(filter), "Compact group selection has a complete tooltip");
                    var driveLabel = Descendants(form).Single(control => control.Name == "driveSelectorLabel");
                    var driveSelector = Descendants(form).Single(control => control.Name == "downloadDriveSelector");
                    Check(new[] { driveLabel, driveSelector, download, upload }.All(control => control.Bottom <= control.Parent.ClientSize.Height && control.Right <= control.Parent.ClientSize.Width), "Translated drive and transfer controls stay within the wrapping toolbar");
                    Check(changedOnly.Width >= changedOnly.GetPreferredSize(Size.Empty).Width, "Long translated changed-only checkbox caption fits");
                    Check(changedOnly.Bottom <= changedOnly.Parent.ClientSize.Height && changedOnly.Right <= changedOnly.Parent.ClientSize.Width, "Long translated changed-only checkbox stays within the wrapping toolbar");
                    foreach (DataGridViewColumn column in grid.Columns)
                        Check(column.Width >= column.HeaderText.Split(' ').Max(word => TextRenderer.MeasureText(word, grid.ColumnHeadersDefaultCellStyle.Font).Width) + 16, "Translated header words fit without clipping: " + column.Name);
                    using (var bitmap = new Bitmap(form.Width, form.Height))
                    {
                        form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                        bitmap.Save(Path.Combine(screenshots, minimum ? "a6-setup-language-minimum.png" : "a6-setup-language.png"));
                    }
                }
                form.Close();
            }
            A6DownloadLanguagePartial(isolated);
            A6DownloadLanguageFailure(isolated);
            File.WriteAllText(path, "{}");
            Exception dialogFailure = null;
            using (var main = new MainForm(ui))
            using (var timer = new Timer { Interval = 20 })
            {
                using (var engine = new Engine(new Configuration(isolated), true)) main.UpdateStatus(engine.Snapshot());
                timer.Tick += (sender, args) => {
                    var dialog = Application.OpenForms.Cast<Form>().SingleOrDefault(window => window.Name == "languageMessageDialog");
                    if (dialog == null) return;
                    timer.Stop();
                    try
                    {
                        Equal(ui.T("A6Setup", "title"), dialog.Text, "A6 load error caption is configurable");
                        Equal("Der A6-Parameterdialog konnte nicht geladen werden: Der A6-Parameterkatalog enthaelt ungueltige Angaben.", Descendants(dialog).OfType<Label>().Single().Text, "A6 load error renders translated wrapper and catalogue diagnostic");
                    }
                    catch (Exception failure) { dialogFailure = failure; }
                    finally { dialog.DialogResult = DialogResult.OK; dialog.Close(); }
                };
                timer.Start();
                var files = main.MainMenuStrip.Items.OfType<ToolStripMenuItem>().Single(item => item.Name == "fileMenu");
                files.DropDownItems.OfType<ToolStripMenuItem>().Single(item => item.Name == "a6SetupMenu").PerformClick();
            }
            if (dialogFailure != null) throw dialogFailure;
        }

        static void A6DownloadLanguageFailure(string isolated)
        {
            string pipe = "SimHub2SimRig.A6DownloadLanguageTest." + Guid.NewGuid().ToString("N");
            using (var engine = new Engine(new Configuration(isolated), true, bus => new VirtualWire(bus.Axes)))
            using (var server = new PipeServer(engine, pipe))
            {
                server.Start(); var ui = new UiContext(isolated, pipe);
                var opening = ui.Call(new Request { Operation = "a6.setup.open" });
                UiUntil(() => opening.IsCompleted, "Translated download test opens the setup interlock");
                opening.GetAwaiter().GetResult();
                using (var form = new A6SetupForm(ui))
                using (var timer = new Timer { Interval = 20 })
                {
                    form.Show(); Application.DoEvents();
                    // The dialog loaded a valid catalogue. Corrupt its source
                    // afterward to exercise a real backend diagnostic over IPC.
                    File.WriteAllText(Path.Combine(isolated, "INI", "A6.json"), "{}");
                    var download = Descendants(form).OfType<Button>().Single(control => control.Name == "downloadParameters");
                    bool errorSeen = false; Exception failure = null;
                    timer.Tick += (sender, args) => {
                        var error = Application.OpenForms.Cast<Form>().SingleOrDefault(window => window.Name == "languageMessageDialog");
                        if (error == null) return;
                        timer.Stop();
                        try
                        {
                            Equal(ui.T("A6Setup", "title"), error.Text, "Download failure caption is configurable");
                            Equal("Herunterladen der Antriebsparameter fehlgeschlagen: Ungueltiger A6-Parameterkatalog", Descendants(error).OfType<Label>().Single().Text, "Real backend error is translated inside the configurable download failure message");
                            Check(download.Enabled && !form.UseWaitCursor, "Translated failure restores controls before showing the error");
                        }
                        catch (Exception ex) { failure = ex; }
                        finally { errorSeen = true; error.DialogResult = DialogResult.OK; error.Close(); }
                    };
                    timer.Start(); download.PerformClick();
                    UiUntil(() => errorSeen, "Download displays the actual translated backend error");
                    form.Close();
                    if (failure != null) throw failure;
                }
                var closing = ui.Call(new Request { Operation = "a6.setup.close" });
                UiUntil(() => closing.IsCompleted, "Translated download test releases the setup interlock");
                closing.GetAwaiter().GetResult();
            }
        }

        static void A6DownloadLanguagePartial(string isolated)
        {
            string pipe = "SimHub2SimRig.A6PartialLanguageTest." + Guid.NewGuid().ToString("N");
            int expectedRead = Json.Read<A6SetupData>(Path.Combine(isolated, "INI", "A6.json")).Parameters.Keys.Count(key => key.StartsWith("C06.", StringComparison.Ordinal)) - 1;
            using (var engine = new Engine(new Configuration(isolated), true, bus => {
                var wire = new VirtualWire(bus.Axes);
                wire.Override = frame => frame[1] == 3 && (frame[2] << 8 | frame[3]) == 0x0617
                    ? Rtu.Seal(new byte[] { frame[0], 0x83, 2 }) : null;
                return wire;
            }))
            using (var server = new PipeServer(engine, pipe))
            {
                server.Start(); var ui = new UiContext(isolated, pipe);
                using (var main = new MainForm(ui))
                using (var timer = new Timer { Interval = 20 })
                {
                    main.UpdateStatus(engine.Snapshot());
                    var menu = main.MainMenuStrip.Items.OfType<ToolStripMenuItem>().Single(item => item.Name == "fileMenu").DropDownItems.OfType<ToolStripMenuItem>().Single(item => item.Name == "a6SetupMenu");
                    int stage = 0; Exception failure = null;
                    timer.Tick += (sender, args) => {
                        var form = main.OwnedForms.OfType<A6SetupForm>().SingleOrDefault();
                        if (form == null) return;
                        try
                        {
                            var download = Descendants(form).OfType<Button>().Single(control => control.Name == "downloadParameters");
                            if (stage == 0)
                            {
                                Descendants(form).OfType<ComboBox>().Single(control => control.Name == "parameterGroupFilter").SelectedItem = "C06";
                                Descendants(form).OfType<ComboBox>().Single(control => control.Name == "downloadDriveSelector").SelectedItem = 3;
                                string path = Path.Combine(isolated, "INI", "A6.json");
                                var updated = Json.Read<Dictionary<string, object>>(path);
                                var updatedParameters = (Dictionary<string, object>)updated["parameters"];
                                ((Dictionary<string, object>)updatedParameters["C06.17"])["name"] = "External catalogue name refreshed after download";
                                Json.Save(path, updated);
                                stage = 1; download.PerformClick(); return;
                            }
                            if (stage == 2) { stage = 3; form.Close(); return; }
                            var warning = Application.OpenForms.Cast<Form>().SingleOrDefault(window => window.Name == "languageMessageDialog");
                            if (warning == null) return;
                            Equal(ui.T("A6Setup", "title"), warning.Text, "Partial-download warning caption is configurable");
                            Equal("Antrieb 3: " + expectedRead + " Parameter gelesen, 1 Parameter ausgelassen. Die bisherigen Werte bleiben erhalten.\nBetroffene Parameter (hoechstens 20): C06.17\nDie Einzelheiten stehen an den betroffenen Zellen und in A6.json.", Descendants(warning).OfType<Label>().Single().Text, "Actual partial-download warning uses translated counts and preserves the unavailable parameter identifier");
                            Check(download.Enabled && !form.UseWaitCursor, "Partial-download warning appears only after restoring the controls");
                            var grid = Descendants(form).OfType<DataGridView>().Single();
                            var unavailable = grid.Rows.Cast<DataGridViewRow>().Single(row => (string)row.Cells[0].Value == "C06.17");
                            Equal("External catalogue name refreshed after download", unavailable.Cells[0].ToolTipText, "Download reload refreshes the hover hint from the updated JSON name");
                            string error = unavailable.Cells["actualValue3"].ErrorText;
                            Check(error.StartsWith("Parameter C06.17 von Antrieb 3 konnte nicht gelesen werden;", StringComparison.Ordinal) && error.Contains("Register 0x0617: Modbus-Fehler 0x02 bei Funktion 0x03"), "Actual partial download reloads a translated per-cell Modbus diagnostic");
                            var label = Descendants(warning).OfType<Label>().Single();
                            Check(label.Height >= label.GetPreferredSize(new Size(label.Width, 0)).Height, "Long translated partial-download warning wraps without vertical clipping");
                            string screenshots = Path.Combine(root, "CSharp", "Tests", "screenshots"); Directory.CreateDirectory(screenshots);
                            using (var bitmap = new Bitmap(warning.Width, warning.Height))
                            {
                                warning.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                                bitmap.Save(Path.Combine(screenshots, "a6-partial-download-language.png"));
                            }
                            stage = 2; warning.DialogResult = DialogResult.OK; warning.Close();
                        }
                        catch (Exception ex)
                        {
                            failure = ex; stage = 3;
                            var warning = Application.OpenForms.Cast<Form>().SingleOrDefault(window => window.Name == "languageMessageDialog");
                            if (warning != null) { warning.DialogResult = DialogResult.OK; warning.Close(); }
                            form.Close();
                        }
                    };
                    timer.Start(); menu.PerformClick();
                    UiUntil(() => stage == 3 && !engine.Snapshot().A6Setup, "Actual menu download displays the translated partial warning and releases the setup interlock", 15);
                    timer.Stop();
                    if (failure != null) throw failure;
                }
            }
        }
    }
}
