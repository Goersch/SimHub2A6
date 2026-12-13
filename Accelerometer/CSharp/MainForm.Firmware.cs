using System;
using System.Drawing;
using System.Windows.Forms;

namespace SimHub2SimRig.Accelerometer
{
    public sealed partial class MainForm
    {
        void CreateFirmwareWindow()
        {
            firmwareWindow = new Form {
                Name = "accelerometerFirmware", Text = language.T("menu_firmware"), Font = Font,
                Size = new Size(1000, 560), MinimumSize = new Size(760, 420),
                StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false
            };
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(12) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 3; i++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            firmwareWindow.Controls.Add(layout);
            var actions = Flow();
            actions.Controls.Add(LabelFor("port", ports)); actions.Controls.Add(ports);
            refresh.Text = language.T("refresh_ports"); connect.Text = language.T("connect"); firmware.Text = language.T("firmware_upload");
            actions.Controls.Add(refresh); actions.Controls.Add(connect); actions.Controls.Add(firmware); layout.Controls.Add(actions, 0, 0);
            var tools = Flow(); cli.Text = FirmwareTool.DiscoverCli(settings.Cli); board.Text = settings.Fqbn;
            tools.Controls.Add(LabelFor("cli", cli)); tools.Controls.Add(cli); tools.Controls.Add(LabelFor("board", board)); tools.Controls.Add(board); layout.Controls.Add(tools, 0, 1);
            layout.Controls.Add(firmwareStatus, 0, 2); layout.Controls.Add(toolOutput, 0, 3);
            layout.SizeChanged += (s, e) => firmwareStatus.MaximumSize = new Size(Math.Max(1, layout.ClientSize.Width - layout.Padding.Horizontal - firmwareStatus.Margin.Horizontal), 0);
            firmwareWindow.FormClosing += async (s, e) => {
                if (closing) return;
                e.Cancel = true;
                if (busy) {
                    firmwareWindow.Enabled = false;
                    if (tool != null) tool.Dispose();
                    if (firmwareOperation != null) await firmwareOperation;
                    if (firmwareWindow.IsDisposed) return;
                    firmwareWindow.Enabled = true;
                }
                firmwareWindow.Hide();
            };
        }
    }
}
