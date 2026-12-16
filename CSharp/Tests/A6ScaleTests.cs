using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using SimHub2SimRig.HMI;
using SimHub2SimRig.Shared;

namespace SimHub2SimRig.Tests
{
    public static partial class TestProgram
    {
        static void A6ScaledValues()
        {
            CultureInfo previous = Thread.CurrentThread.CurrentCulture;
            try
            {
                foreach (string culture in new[] { "de-DE", "en-US" })
                {
                    Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                    string isolated = PrepareA6(), path = Path.Combine(isolated, "INI/A6.json");
                    var document = Json.Read<Dictionary<string, object>>(path);
                    var parameters = (Dictionary<string, object>)document["parameters"];
                    ((Dictionary<string, object>)parameters["C01.14"])["unit"] = "0,1%";
                    ((Dictionary<string, object>)parameters["C00.00"])["unit"] = "0.01";
                    var inertia = (Dictionary<string, object>)parameters["C00.06"];
                    ((Dictionary<string, object>)inertia["actualValues"])["4"] = 180;
                    ((Dictionary<string, object>)((Dictionary<string, object>)parameters["C1B.12"])["actualValues"])["4"] = -2621440;
                    // Exercise signed/unsigned endpoints with a display factor as well.
                    ((Dictionary<string, object>)parameters["C06.0A"])["Factor"] = 100;
                    ((Dictionary<string, object>)parameters["C00.02"])["Factor"] = 100;
                    ((Dictionary<string, object>)parameters["C00.00"]).Remove("Factor");
                    Json.Save(path, document);
                    string original = File.ReadAllText(path);
                    var catalogue = Json.Read<A6SetupData>(path);
                    Equal(1, catalogue.Parameters["C00.00"].Factor, "Older catalogue entries without Factor default to one");
                    using (var form = new A6SetupForm(new UiContext(isolated)))
                    {
                        form.Show(); Application.DoEvents();
                        var grid = Descendants(form).OfType<DataGridView>().Single();
                        Func<string, DataGridViewRow> rowFor = key => grid.Rows.Cast<DataGridViewRow>().Single(r => (string)r.Cells[0].Value == key);
                        var units = new Dictionary<string, string> {
                            { "0.1rad/s", "rad/s" }, { "0.1Hz", "Hz" }, { "0.01ms", "ms" },
                            { "0.1%", "%" }, { "0,1%", "%" }, { "0.1ms", "ms" },
                            { "0.1rpm", "rpm" }, { "0.1mV", "mV" }, { "0.01", "-" },
                            { "0.1\u2103", "\u2103" }, { "0.1 times", "times" }, { "0.01r", "r" }, { "0.01us", "us" }
                        };
                        foreach (var pair in catalogue.Parameters)
                        {
                            var row = rowFor(pair.Key); var parameter = pair.Value;
                            string unit;
                            Equal(units.TryGetValue(parameter.Unit, out unit) ? unit : parameter.Unit, Convert.ToString(row.Cells["unit"].Value), "Unit displays only its physical unit: " + pair.Key);
                            Equal(parameter.ValueRangeFrom / (decimal)parameter.Factor, Convert.ToDecimal(row.Cells["range_from"].Value), "Scaled lower bound " + pair.Key);
                            Equal(parameter.ValueRangeTo / (decimal)parameter.Factor, Convert.ToDecimal(row.Cells["range_to"].Value), "Scaled upper bound " + pair.Key);
                            Equal(parameter.Default / (decimal)parameter.Factor, Convert.ToDecimal(row.Cells["default"].Value), "Scaled default " + pair.Key);
                            for (int drive = 1; drive <= 7; drive++)
                            {
                                Equal(parameter.ActualValues[drive.ToString()] / (decimal)parameter.Factor, Convert.ToDecimal(row.Cells["actualValue" + drive].Value), "Scaled value " + pair.Key + " / " + drive);
                                Equal(parameter.ReadOnly, row.Cells["actualValue" + drive].ReadOnly, "Drive-cell access matches the manual: " + pair.Key);
                            }
                        }
                        Func<string, int, decimal, bool> edit = (key, drive, value) => {
                            grid.CurrentCell = rowFor(key).Cells["actualValue" + drive]; grid.BeginEdit(true);
                            ((DataGridViewTextBoxEditingControl)grid.EditingControl).Text = value.ToString(CultureInfo.CurrentCulture);
                            bool accepted = (bool)typeof(A6SetupForm).GetMethod("CommitEdit", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(form, null);
                            Application.DoEvents(); return accepted;
                        };
                        Func<DataGridViewRow, A6SetupParameter> model = row => (A6SetupParameter)row.Tag.GetType().GetField("Parameter").GetValue(row.Tag);
                        var inertiaRow = rowFor("C00.06"); var cell = inertiaRow.Cells["actualValue4"];
                        var feedback = rowFor("C1B.12").Cells["actualValue4"];
                        Equal(-2621440m, Convert.ToDecimal(feedback.Value), "Read-only encoder feedback remains visible");
                        grid.CurrentCell = feedback;
                        Check(!grid.BeginEdit(true), "Read-only encoder feedback cannot enter edit mode");
                        Check(feedback.ToolTipText.Length > 0, "Read-only cells explain their access mode in a localized tooltip");
                        Equal(1.8m, Convert.ToDecimal(cell.Value), "Raw 180 displays exactly as 1.8");
                        Equal(Color.Yellow, cell.Style.BackColor, "Loaded non-default fraction is yellow");
                        Descendants(form).OfType<ComboBox>().Single(c => c.Name == "downloadDriveSelector").SelectedItem = 4;
                        var upload = Descendants(form).OfType<Button>().Single(c => c.Name == "uploadParameters");
                        Check(!upload.Enabled, "Display scaling alone does not mark values edited");
                        Check(edit("C00.06", 4, 1.81m), "Fractional value is editable in " + culture);
                        Equal(181L, model(inertiaRow).ActualValues["4"], "Edited display fraction converts back to exact raw value");
                        Check(upload.Enabled, "Fractional edit enables upload for selected drive");
                        Check(!edit("C00.06", 4, 1.801m), "Sub-register precision is rejected without rounding");
                        grid.CancelEdit();
                        Equal(181L, model(inertiaRow).ActualValues["4"], "Rejected fraction preserves last accepted raw value");
                        Check(!edit("C00.06", 4, 120.01m), "Scaled upper bound is enforced"); grid.CancelEdit();
                        Check(edit("C00.06", 4, 1.8m), "Original fraction can be restored");
                        Check(!upload.Enabled, "Restoring original fraction clears edited state");
                        Check(edit("C00.06", 4, 1m), "Default can be restored on the scaled display");
                        Equal(100L, model(inertiaRow).ActualValues["4"], "Displayed default maps to raw default");
                        Equal(Color.White, cell.Style.BackColor, "Scaled default is not yellow");
                        Check(upload.Enabled, "Restoring default still differs from the original reading");
                        var changed = Descendants(form).OfType<CheckBox>().Single(c => c.Name == "editedChangedOnlyFilter");
                        changed.Checked = true;
                        Check(inertiaRow.Visible, "Changed-only includes a red edit equal to scaled default");
                        changed.Checked = false;
                        Check(edit("C01.14", 1, 1.8m), "Factor 10 for 0.1-percent units supports one decimal place");
                        Equal(18L, model(rowFor("C01.14")).ActualValues["1"], "Updated percent-unit factor maps displayed 1.8 to raw 18");
                        Check(edit("C01.20", 1, 0.1m), "Factor 10 supports fractional values");
                        Equal(1L, model(rowFor("C01.20")).ActualValues["1"], "Small fractional edit retains raw one");
                        Check(edit("C00.02", 7, 42949672.95m), "Scaled unsigned 32-bit upper bound remains exact");
                        Equal((long)uint.MaxValue, model(rowFor("C00.02")).ActualValues["7"], "Unsigned endpoint survives conversion");
                        Check(edit("C06.0A", 1, -21474836.48m), "Scaled signed 32-bit lower bound remains exact");
                        Equal((long)int.MinValue, model(rowFor("C06.0A")).ActualValues["1"], "Signed endpoint survives conversion");
                        form.Close();
                    }
                    Equal(original, File.ReadAllText(path), "HMI scaling/editing leaves JSON raw values and metadata untouched");
                    inertia["Factor"] = 0; Json.Save(path, document);
                    Throws<InvalidDataException>(() => { using (var invalid = new A6SetupForm(new UiContext(isolated))) { } }, "Zero factor is rejected before division");
                }
            }
            finally { Thread.CurrentThread.CurrentCulture = previous; }
        }
    }
}
