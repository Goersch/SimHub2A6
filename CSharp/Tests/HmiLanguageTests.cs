using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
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
        static void HmiLanguagePresentation()
        {
            string isolated = Prepare(root), path = Path.Combine(isolated, "INI", "Language.ini");
            string languageText = File.ReadAllText(path);
            var original = new Ini(path);
            Action<string, string, string> change = (section, key, value) => {
                string pattern = @"(?ms)(^\[" + Regex.Escape(section) + @"\]\r?\n)(.*?)(?=^\[|\z)";
                languageText = Regex.Replace(languageText, pattern, match => match.Groups[1].Value + Regex.Replace(match.Groups[2].Value, @"(?m)^" + Regex.Escape(key) + @"\s*=.*$", key + " = " + value));
            };
            change("MainDialog", "hmi_title", "Parametrierte Hauptanzeige");
            change("MainDialog", "initialize", "Initialisierung anfordern");
            change("MainDialog", "start_com", "Kommunikation starten");
            change("MainDialog", "drive_fault", "Antriebsfehler aus Sprachdatei");
            change("Panels", "mode", "Betriebsarten aus Sprachdatei");
            change("Panels", "simhub_toggle", "SimHub umschalten");
            change("Panels", "sender_simhub_cycle", "Senden bei jedem neuen SimHub-Datensatz");
            change("Panels", "chart_both", "Beide Messreihen aus Sprachdatei");
            change("Common", "unit_ms", "Millisekunden");
            change("Common", "button_ok", "Bestaetigen");
            change("Common", "button_cancel", "Abbrechen");
            change("History", "title", "Parametrierte Meldungen");
            change("History", "date", "Datum aus Sprachdatei");
            change("Formats", "log_date", "yyyy'/'MM'/'dd");
            change("Formats", "log_time", "HH-mm-ss");
            change("Formats", "leveling_offset", "Offset {value:.1f} Millimeter");
            change("Formats", "playtime", "{hours:02d} Stunden {minutes:02d} Minuten");
            change("Analysis", "playback_playing", "Wiedergabe laeuft");
            change("Analysis", "playback_status", "{state}: {file} bei {seconds:.1f} Sekunden");
            for (int axis = 1; axis <= 7; axis++) change("Analysis", "axis_" + axis, "Identische Achsenbezeichnung");
            foreach (string key in new[] { "signal_target", "signal_calculated_actual", "signal_actual", "signal_ground_deviation" }) change("Analysis", key, "Identische Signalbezeichnung");
            string initializationKey = original.Keys("MessageTexts").Single(key => original.Get("MessagePatterns", key) == "^Initialization$");
            change("MessageTexts", initializationKey, "Initialisierung aus Sprachdatei");
            string crcKey = original.Keys("MessageTexts").Single(key => original.Get("MessageTexts", key) == "Modbus CRC error");
            change("MessageTexts", crcKey, "CRC-Pruefung fehlgeschlagen");
            change("MessageTexts", "port_error", "USB-Anschluss {port} nicht erreichbar; erneuter Verbindungsversuch nach {seconds} Sekunden");
            change("MessageTexts", "port_error_details", "USB-Anschluss {port} nicht erreichbar; erneuter Verbindungsversuch nach {seconds} Sekunden: {error}");
            change("MessageTexts", "telemetry", "Achse {axis}: {error}");
            change("MessageTexts", "modbus_response", "Antwort des Modbus-Teilnehmers {axis} am Anschluss {port}, angefragte Teilnehmeradresse {requested_axis}, Registeradresse {register}: {error}");
            change("MessageTexts", "modbus_exception", "Modbus-Fehler {code} (Funktion {function})");
            change("Diagnostics", "modbus_exception_4_hint", "VOR DER FEHLERSUCHE PRUEFEN, OB DIE PLATINE IM MODUS *SIMHUB* UND NICHT IM MODUS *LOCAL* STEHT");
            change("MessageTexts", "invalid_a6_init", "Ungueltiger Treiberparameter aus Sprachdatei: {setting}");
            change("MessageTexts", "nonnegative_value", "Wartezeit muss mindestens null sein: {setting}");
            change("MessageTexts", "duplicate_section", "Doppelter Konfigurationsabschnitt: {section}");
            change("MessageTexts", "positive_value", "Konfigurationswert muss positiv sein: {setting}");
            change("MessageTexts", "message_082", "CSV-Dateinamen aus LOG/SimHubData auswaehlen");
            File.WriteAllText(path, languageText);
            var ui = new UiContext(isolated, "SimHub2SimRig.LanguageTest." + Guid.NewGuid().ToString("N"));
            string screenshots = Path.Combine(root, "CSharp", "Tests", "screenshots");
            Directory.CreateDirectory(screenshots);
            Check(ui.Language.Keys("MessagePatterns").OrderBy(k => k).SequenceEqual(ui.Language.Keys("MessageTexts").OrderBy(k => k)), "Every diagnostic pattern has exactly one configurable template");
            foreach (string key in ui.Language.Keys("MessagePatterns"))
            {
                var regex = new Regex(ui.Language.Get("MessagePatterns", key));
                string[] groups = regex.GetGroupNames();
                foreach (Match placeholder in Regex.Matches(ui.Language.Get("MessageTexts", key), @"\{(\w+)(?::[^}]+)?\}")) Check(groups.Contains(placeholder.Groups[1].Value), "Diagnostic template binds a captured field: " + key);
            }
            Equal("Offset " + 1.25.ToString("F1") + " Millimeter", ui.F("Formats", "leveling_offset", "value", 1.25), "Python-style precision is configurable");
            Equal("02 Stunden 07 Minuten", ui.F("Formats", "playtime", "hours", 2, "minutes", 7), "Named integer widths are configurable");
            Equal("Initialisierung aus Sprachdatei", ui.Message("Initialization"), "Activity values use configurable presentation");
            Equal("Achse 4: Initialisierung aus Sprachdatei", ui.Message("Telemetry axis 4: Initialization"), "Nested diagnostic contexts are translated");
            Equal("COM port Initialization opened successfully", ui.Message("COM port Initialization opened successfully"), "Captured port data is never translated");
            Equal("System.InvalidOperationException: Initialisierung aus Sprachdatei", ui.Message("System.InvalidOperationException: Initialization"), "CLR exception prefixes retain the localized error");
            Equal("SimHub2SimRig.Com.CrcException: CRC-Pruefung fehlgeschlagen", ui.Message("SimHub2SimRig.Com.CrcException: Modbus CRC error"), "Application exception prefixes stay raw while the message is translated");
            const string retryActivity = "COM Error (COM7) - I try again in 1.5 seconds";
            const string translatedRetry = "USB-Anschluss COM7 nicht erreichbar; erneuter Verbindungsversuch nach 1.5 Sekunden";
            Equal(translatedRetry, ui.Message(retryActivity), "Fractional retry delay uses the configured presentation template");
            Equal(translatedRetry + ": External USB detail 42", ui.Message(retryActivity + ": External USB detail 42"), "Retry diagnostics preserve raw external detail and configured seconds");
            Equal("External USB detail 42", ui.Message("External USB detail 42"), "Unknown external diagnostics remain available");
            Equal("Select a CSV file name from LOG/SimHubData", original.Get("MessageTexts", "message_082"), "Recording selection diagnostic points to the relocated CSV directory");
            Check(Regex.IsMatch("Select a CSV file name from SimHubData", original.Get("MessagePatterns", "message_082")), "Recording selection keeps its stable backend diagnostic pattern");
            Equal("CSV-Dateinamen aus LOG/SimHubData auswaehlen", ui.Message("Select a CSV file name from SimHubData"), "Recording selection diagnostic uses the configurable relocated path wording");
            Equal("System.ArgumentException: CSV-Dateinamen aus LOG/SimHubData auswaehlen", ui.Message("System.ArgumentException: Select a CSV file name from SimHubData"), "Recording selection localizes inside exception context");
            Equal("Ungueltiger Treiberparameter aus Sprachdatei: a6_init.c03_02", ui.Message("Invalid A6 initialization parameter: a6_init.c03_02"), "INIT validation is configurable while the setting identifier stays intact");
            Equal("Wartezeit muss mindestens null sein: a6_init.save_delay_ms", ui.Message("Must be nonnegative: a6_init.save_delay_ms"), "INIT wait validation comes from Language.ini");
            Equal("Konfigurationswert muss positiv sein: control:operation_timeout_s", ui.Message("Must be positive: control:operation_timeout_s"), "Moved configuration settings retain their identifiers inside translated diagnostics");
            string duplicatePath = Path.Combine(isolated, "INI", "duplicate-section-test.ini");
            File.WriteAllText(duplicatePath, "[axis_4_7]\naxes = 4,5,6,7\n");
            try
            {
                new Ini(duplicatePath, duplicatePath);
                throw new Exception("Expected a duplicate section across configuration files");
            }
            catch (InvalidDataException error)
            {
                Equal("Doppelter Konfigurationsabschnitt: axis_4_7", ui.Message(error.Message), "Multi-file duplicate diagnostics translate while preserving the grouped-axis section name");
                Equal("System.IO.InvalidDataException: Doppelter Konfigurationsabschnitt: axis_4_7", ui.Message("System.IO.InvalidDataException: " + error.Message), "Multi-file configuration diagnostics translate inside exception context");
            }
            Equal("System.IO.InvalidDataException: Ungueltiger Treiberparameter aus Sprachdatei: a6_init.c04_01", ui.Message("System.IO.InvalidDataException: Invalid A6 initialization parameter: a6_init.c04_01"), "Nested INIT validation retains the technical exception type");
            const string modbusError = "Modbus response on COM7, axis 6, requested axis 4, register 0x1100: Modbus exception 0x04 (function 0x06)";
            const string translatedModbusError = "Antwort des Modbus-Teilnehmers 6 am Anschluss COM7, angefragte Teilnehmeradresse 4, Registeradresse 0x1100: Modbus-Fehler 0x04 (Funktion 0x06)";
            const string defaultPcbHint = "CHECK IF PCB IS IN *SIMHUB* AND NOT IN *LOCAL* POSTION";
            Equal(defaultPcbHint, original.Get("Diagnostics", "modbus_exception_4_hint"), "Default PCB hint preserves the requested uppercase wording and literal mode markers");
            Equal(defaultPcbHint + " | " + translatedModbusError, ui.Message(defaultPcbHint + " | " + modbusError), "PCB hint is first and the existing device diagnostic still translates");
            string pcbHint = ui.Language.Get("Diagnostics", "modbus_exception_4_hint");
            string hintedModbusError = pcbHint + " | " + modbusError;
            string translatedHintedModbusError = pcbHint + " | " + translatedModbusError;
            Equal(translatedHintedModbusError, ui.Message(hintedModbusError), "Configured PCB hint retains its wording without a duplicate prefix");
            Equal("System.IO.IOException: " + translatedHintedModbusError, ui.Message("System.IO.IOException: " + hintedModbusError), "Exception context retains the hint before the translated diagnostic");
            Equal("Achse 4: " + translatedHintedModbusError, ui.Message("Telemetry axis 4: " + hintedModbusError), "Telemetry preserves the PCB hint and nested Modbus fields");
            Equal(translatedModbusError.Replace("0x04", "0x03"), ui.Message(modbusError.Replace("0x04", "0x03")), "Other Modbus errors do not acquire a PCB hint at presentation");
            var diagnosticConfig = new Configuration(isolated);
            using (var bus = new Modbus(diagnosticConfig))
            {
                bus.Connect(b => new VirtualWire(b.Axes) { Override = f => Rtu.Seal(new byte[] { f[0], (byte)(f[1] | 0x80), 4 }) });
                try { bus.Read(diagnosticConfig.Enabled().First(), 0x1100); throw new Exception("Expected PCB diagnostic from the virtual drive"); }
                catch (IOException error)
                {
                    Check(error.Message.StartsWith(pcbHint + " | ", StringComparison.Ordinal), "The backend uses the edited Language.ini hint before its existing diagnostic");
                    Check(!error.Message.Contains(defaultPcbHint), "The backend does not retain a hard-coded default hint");
                    Equal(pcbHint + " | " + ui.Message(error.Message.Substring(pcbHint.Length + 3)), ui.Message(error.Message), "The live diagnostic presentation keeps the configured prefix and translates the original error");
                }
            }
            Equal(translatedModbusError, ui.Message(modbusError), "Modbus participant, port, request address and register retain their data in a configurable template");
            Equal("System.IO.IOException: " + translatedModbusError, ui.Message("System.IO.IOException: " + modbusError), "Modbus context and nested exception wording translate recursively");
            Equal("Achse 4: " + translatedModbusError, ui.Message("Telemetry axis 4: " + modbusError), "Telemetry preserves the actual responding participant independently of the requested axis");
            Status status;
            using (var engine = new Engine(new Configuration(isolated), true)) status = engine.Snapshot();
            status.Initialized = true; status.Playback = "stopped"; status.Mode = "simhub";
            using (var main = new MainForm(ui))
            {
                main.UpdateStatus(status);
                Equal("Parametrierte Hauptanzeige", main.Text, "Window title comes from Language.ini");
                Equal("Initialisierung anfordern", Descendants(main).OfType<Button>().Single(b => b.Name == "initialize").Text, "INIT label is configurable");
                Equal("Kommunikation starten", Descendants(main).OfType<Button>().Single(b => b.Name == "startCom").Text, "START label is configurable");
                var simHub = Descendants(main).OfType<Button>().Single(b => b.Name == "simHub");
                Equal("SimHub umschalten", simHub.Text, "SimHub button caption comes from the edited Language.ini");
                var mode = main.MainMenuStrip.Items.OfType<ToolStripMenuItem>().Single(m => m.Name == "modeMenu");
                Equal("Betriebsarten aus Sprachdatei", mode.Text, "Menu labels use stable technical names");
                var senderItems = mode.DropDownItems.OfType<ToolStripMenuItem>().Where(item => item.Name.StartsWith("senderMode_")).ToArray();
                Equal("Senden bei jedem neuen SimHub-Datensatz", senderItems.Single(item => (string)item.Tag == "simhub_cycle").Text, "Sender mode menu text is configurable");
                Check(!mode.DropDownItems.OfType<ToolStripControlHost>().Any(), "Sender selection uses the same menu-item style as the motion modes");
                Equal(2, mode.DropDownItems.OfType<ToolStripMenuItem>().Count(item => item.Checked), "One motion mode and one independent sender mode are checked");
                var both = Descendants(main).OfType<RadioButton>().Single(r => (string)r.Tag == "Both");
                Check(both.Checked, "Both charts remain selected with a translated caption");
                Equal("Beide Messreihen aus Sprachdatei", both.Text, "Chart selection uses Language.ini");
                main.StartPosition = FormStartPosition.Manual; main.Location = new Point(-30000, -30000); main.ShowInTaskbar = false; main.Opacity = 0; main.Show();
                Size normalSize = main.Size;
                foreach (bool minimum in new[] { false, true })
                {
                    main.Size = minimum ? main.MinimumSize : normalSize;
                    main.PerformLayout();
                    foreach (string motionMode in new[] { "center", "actual_positions", "simhub" })
                    {
                        status.Mode = motionMode; main.UpdateStatus(status);
                        Equal("SimHub umschalten", simHub.Text, "Dynamic mode updates preserve the localized SimHub caption");
                        Equal(motionMode == "center" ? Color.Firebrick : Color.ForestGreen, simHub.BackColor, "Localized SimHub button follows the confirmed mode");
                        Check(simHub.ClientSize.Width >= TextRenderer.MeasureText(simHub.Text, simHub.Font).Width + 8, "Longer SimHub caption fits at minimum=" + minimum);
                        Rectangle bounds = simHub.RectangleToScreen(simHub.ClientRectangle);
                        for (Control parent = simHub.Parent; parent != null; parent = parent.Parent)
                            Check(parent.ClientRectangle.Contains(parent.RectangleToClient(bounds)), "Localized SimHub button remains inside its ancestors");
                    }
                    using (var bitmap = new Bitmap(main.Width, main.Height))
                    {
                        main.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                        bitmap.Save(Path.Combine(screenshots, minimum ? "language-simhub-minimum.png" : "language-simhub.png"));
                    }
                }
                main.Size = normalSize;
                mode.DropDown.Opacity = 0; mode.ShowDropDown();
                foreach (ToolStripMenuItem item in senderItems)
                {
                    Check(mode.DropDown.ClientRectangle.Contains(item.Bounds), "Translated sender menu item stays inside the popup");
                    Check(item.Width >= TextRenderer.MeasureText(item.Text, item.Font).Width, "Translated sender caption has enough width");
                }
                using (var bitmap = new Bitmap(mode.DropDown.Width, mode.DropDown.Height))
                {
                    mode.DropDown.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                    bitmap.Save(Path.Combine(screenshots, "language-mode.png"));
                }
                mode.HideDropDown();
                status.Activity = retryActivity; status.LastError = "External USB detail 42";
                status.Messages = new string[0];
                main.UpdateStatus(status);
                var retryLog = Descendants(main).OfType<LogTable>().Single(table => table.Name == "statusHistory");
                Check(retryLog.Rows.Cast<DataGridViewRow>().Any(row => Convert.ToString(row.Cells["message"].Value).Contains(translatedRetry)), "Dynamic retry status uses translated text with the configured delay");
                status.Activity = "";
                status.LastError = hintedModbusError;
                status.Messages = new string[0];
                main.UpdateStatus(status);
                var statusLog = Descendants(main).OfType<LogTable>().Single(table => table.Name == "statusHistory");
                Check(statusLog.Rows.Cast<DataGridViewRow>().Any(row => Convert.ToString(row.Cells["message"].Value).Contains(translatedHintedModbusError)), "Dynamic status errors show the configured PCB hint before the Modbus participant template");
                status.Messages = new[] { "2026-11-18 12:34:58.123 " + hintedModbusError };
                main.UpdateStatus(status);
                Equal(translatedHintedModbusError, Convert.ToString(statusLog.Rows[statusLog.Rows.Count - 1].Cells["message"].Value), "Dynamic COM history translates the full Modbus diagnostic after the PCB hint");
            }
            using (var table = new LogTable(false, ui))
            {
                table.AddMessage("[COM] 2026-11-18 12:34:56.789 Initialization");
                Equal("Datum aus Sprachdatei", table.Columns[0].HeaderText, "History headers are configurable");
                Check(table.Columns[0].Width >= TextRenderer.MeasureText(table.Columns[0].HeaderText, table.Font).Width + 16, "Long translated history headers have enough width");
                Equal("2026/11/18", Convert.ToString(table.Rows[0].Cells[0].Value), "History date format is configurable");
                Equal("12-34-56", Convert.ToString(table.Rows[0].Cells[1].Value), "History time format is configurable");
                Equal("Initialisierung aus Sprachdatei", Convert.ToString(table.Rows[0].Cells[3].Value), "History translates presentation only");
                Equal("[COM] 2026-11-18 12:34:56.789 Initialization", (string)table.Rows[0].Tag, "Raw log entry stays intact");
                const string initializationError = "[COM] 2026-11-18 12:34:57.123 Invalid A6 initialization parameter: a6_init.c03_02";
                table.AddMessage(initializationError);
                Equal("Ungueltiger Treiberparameter aus Sprachdatei: a6_init.c03_02", Convert.ToString(table.Rows[1].Cells[3].Value), "Dynamic INIT diagnostics use the configured language template");
                Equal(initializationError, (string)table.Rows[1].Tag, "INIT diagnostic localization preserves the original log record");
                string modbusLog = "[COM] 2026-11-18 12:34:58.123 " + hintedModbusError;
                table.AddMessage(modbusLog);
                Equal(translatedHintedModbusError, Convert.ToString(table.Rows[2].Cells["message"].Value), "History shows the PCB hint before the localized Modbus participant diagnostic");
                Equal(modbusLog, (string)table.Rows[2].Tag, "Modbus localization preserves the original log record");
            }
            using (var chart = new SenderIntervalChart(60, ui)) Equal("Millisekunden", chart.ChartAreas[0].AxisY.Title, "Chart units are configurable");
            using (var history = new StatusHistoryForm(new string[0], ui)) Equal("Parametrierte Meldungen", history.Text, "History title is configurable");
            using (var history = new StatusHistoryForm(new[] { "[COM] 2026-11-18 12:34:58.123 " + hintedModbusError }, ui))
            {
                history.StartPosition = FormStartPosition.Manual; history.Location = new Point(-30000, -30000); history.Opacity = 0; history.Show();
                var messages = Descendants(history).OfType<LogTable>().Single(table => table.Name == "fullStatusHistory");
                Check(messages.Columns["message"].Width >= TextRenderer.MeasureText(translatedHintedModbusError, messages.Font).Width + 16, "Long translated Modbus diagnostics and PCB hints have a full-width history column");
                Check(messages.ScrollBars == ScrollBars.Both, "Long Modbus diagnostics remain accessible through horizontal history scrolling");
                using (var bitmap = new Bitmap(history.Width, history.Height))
                {
                    history.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                    bitmap.Save(Path.Combine(screenshots, "language-modbus-history.png"));
                }
            }
            using (var analysis = new AnalysisForm(ui))
            {
                foreach (CheckBox signal in Descendants(analysis).OfType<CheckBox>()) signal.Checked = true;
                analysis.SetPreview(new[] { new Sample { Target = new double[7], Calculated = new double[7], Actual = new double[7], Ground = new double[7] } });
                Equal(25, Descendants(analysis).OfType<Chart>().Single().Series.Count, "Identical translated legend captions do not collide with series IDs");
                status.Analysis = true; status.Playback = "playing"; status.PlaybackFile = "Initialization.csv"; status.PlaybackSeconds = 1.25;
                analysis.UpdateStatus(status);
                Check(Descendants(analysis).OfType<Label>().Any(label => label.Text == "Wiedergabe laeuft: Initialization.csv bei " + 1.25.ToString("F1") + " Sekunden"), "Dynamic playback state and time are configurable while file data stays intact");
            }
            using (var timer = new Timer { Interval = 20 })
            {
                Exception dialogFailure = null;
                timer.Tick += (s, e) => {
                    var dialog = Application.OpenForms.Cast<Form>().SingleOrDefault(f => f.Name == "languageMessageDialog");
                    if (dialog == null) return;
                    timer.Stop();
                    try
                    {
                        var buttons = Descendants(dialog).OfType<Button>().ToArray();
                        Check(buttons.Any(b => b.Text == "Bestaetigen") && buttons.Any(b => b.Text == "Abbrechen"), "Standard dialog button captions come from Language.ini");
                        using (var bitmap = new Bitmap(dialog.Width, dialog.Height))
                        {
                            dialog.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                            bitmap.Save(Path.Combine(screenshots, "language-dialog.png"));
                        }
                        buttons.Single(b => b.DialogResult == DialogResult.Cancel).PerformClick();
                    }
                    catch (Exception failure) { dialogFailure = failure; dialog.DialogResult = DialogResult.Cancel; dialog.Close(); }
                };
                timer.Start();
                Equal(DialogResult.Cancel, ui.ShowMessage(null, "Language dialog body", "Language dialog test", MessageBoxButtons.OKCancel, MessageBoxIcon.Information), "Localized dialog preserves its result");
                if (dialogFailure != null) throw dialogFailure;
            }
        }
    }
}
