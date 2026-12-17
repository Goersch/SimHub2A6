using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using SimHub2SimRig.HMI;

namespace SimHub2SimRig.Tests
{
    public static partial class TestProgram
    {
        static void A6DriveColumnSelection()
        {
            string isolated = PrepareA6(), path = Path.Combine(isolated, "INI/A6.json");
            string original = File.ReadAllText(path);
            using (var form = new A6SetupForm(new UiContext(isolated)))
            {
                form.Show(); Application.DoEvents();
                var grid = Descendants(form).OfType<DataGridView>().Single();
                var drive = Descendants(form).OfType<ComboBox>().Single(control => control.Name == "downloadDriveSelector");
                var group = Descendants(form).OfType<ComboBox>().Single(control => control.Name == "parameterGroupFilter");
                var upload = Descendants(form).OfType<Button>().Single(control => control.Name == "uploadParameters");
                Func<string, DataGridViewRow> rowFor = key => grid.Rows.Cast<DataGridViewRow>().Single(row => (string)row.Cells[0].Value == key);
                Action<int> clickHeader = column => {
                    // Finish pending layout after filtering before targeting a native click.
                    Application.DoEvents();
                    if (!grid.Columns[column].Displayed) grid.FirstDisplayedScrollingColumnIndex = column;
                    Rectangle bounds = grid.GetCellDisplayRectangle(column, -1, true);
                    var hit = grid.HitTest(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
                    Equal(DataGridViewHitTestType.ColumnHeader, hit.Type, "Header is visible");
                    Equal(column, hit.ColumnIndex, "Click targets the requested column");
                    var point = new IntPtr((bounds.Left + bounds.Width / 2) | ((bounds.Top + bounds.Height / 2) << 16));
                    A6SendMessage(grid.Handle, 0x0200, IntPtr.Zero, point); // WM_MOUSEMOVE before button down
                    A6SendMessage(grid.Handle, 0x0201, new IntPtr(1), point);
                    A6SendMessage(grid.Handle, 0x0202, IntPtr.Zero, point);
                    Application.DoEvents();
                };
                Func<int, int> borderPixels = column => {
                    using (var bitmap = new Bitmap(grid.Width, grid.Height))
                    {
                        grid.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                        int left = grid.GetColumnDisplayRectangle(column, true).Left;
                        return Enumerable.Range(grid.ColumnHeadersHeight + 5, 200).Count(y =>
                            Enumerable.Range(left, 4).Any(x => bitmap.GetPixel(x, y).ToArgb() == SystemColors.Highlight.ToArgb()));
                    }
                };
                var cell = rowFor("C00.06").Cells["actualValue4"];
                grid.CurrentCell = cell; grid.BeginEdit(true);
                ((DataGridViewTextBoxEditingControl)grid.EditingControl).Text = 1.8m.ToString(CultureInfo.CurrentCulture);
                Check((bool)typeof(A6SetupForm).GetMethod("CommitEdit", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(form, null), "Prepare an edit on drive four");
                group.SelectedItem = "C01";
                Check(borderPixels(5) > 180, "Initially selected drive one has a continuous column outline");
                clickHeader(8);
                Equal(4, (int)drive.SelectedItem, "Clicking header four selects drive four in the combo");
                Check(upload.Enabled, "Header selection updates upload eligibility, including hidden-group edits");
                Check(borderPixels(8) > 180 && borderPixels(5) < 20, "The outline moves to the clicked drive column");
                clickHeader(0);
                Equal(4, (int)drive.SelectedItem, "Metadata headers do not change the selected drive");
                grid.CurrentCell = rowFor("C01.20").Cells["actualValue4"]; grid.BeginEdit(true);
                ((DataGridViewTextBoxEditingControl)grid.EditingControl).Text = "1281";
                clickHeader(11);
                Equal(4, (int)drive.SelectedItem, "Header selection cannot bypass invalid input validation");
                grid.CancelEdit();
                drive.SelectedItem = 7; Application.DoEvents();
                Check(!upload.Enabled && borderPixels(11) > 180 && borderPixels(8) < 20, "Combo selection moves the same outline and updates upload eligibility");
                clickHeader(8);
                group.SelectedItem = "C00";
                Check(borderPixels(8) > 180, "Column outline survives parameter-group filtering");
                grid.CurrentCell = rowFor("C00.06").Cells["actualValue4"]; grid.EndEdit(); grid.CurrentCell = rowFor("C00.06").Cells[0];
                Application.DoEvents();
                using (var bitmap = new Bitmap(grid.Width, grid.Height))
                {
                    grid.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                    Rectangle bounds = grid.GetCellDisplayRectangle(8, rowFor("C00.06").Index, false);
                    Check(Enumerable.Range(bounds.Left + 5, bounds.Width - 10).Any(x => bitmap.GetPixel(x, bounds.Bottom - 3).R > 220 && bitmap.GetPixel(x, bounds.Bottom - 3).G < 50), "Red edited-cell border remains visible inside the selected column outline");
                }
                group.SelectedItem = "C1B";
                var feedback = rowFor("C1B.12").Cells["actualValue4"];
                grid.CurrentCell = feedback;
                Check(!grid.BeginEdit(true), "Selecting a drive column preserves read-only protection");
                string screenshots = Path.Combine(root, "CSharp/Tests/screenshots"); Directory.CreateDirectory(screenshots);
                using (var bitmap = new Bitmap(form.Width, form.Height))
                {
                    form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                    bitmap.Save(Path.Combine(screenshots, "a6-selected-drive.png"));
                }
                form.Close();
            }
            Equal(original, File.ReadAllText(path), "Unit formatting and drive selection leave the catalogue untouched");
        }
    }
}
