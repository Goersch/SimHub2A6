using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using SimHub2SimRig.Com;
using SimHub2SimRig.HMI;
using SimHub2SimRig.Shared;

namespace SimHub2SimRig.Tests
{
    public static partial class TestProgram
    {
        static void SimHubButton()
        {
            string isolated = Prepare(root), pipe = "SimHub2SimRig.ToggleTest." + Guid.NewGuid().ToString("N");
            using (var engine = new Engine(new Configuration(isolated), true))
            using (var server = new PipeServer(engine, pipe))
            using (var main = new MainForm(new UiContext(isolated, pipe)))
            {
                ((System.Windows.Forms.Timer)typeof(MainForm).GetField("refresh", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(main)).Stop();
                var button = Descendants(main).OfType<Button>().Single(b => b.Name == "simHub");
                var menu = main.MainMenuStrip.Items.OfType<ToolStripMenuItem>().Single(m => m.Name == "modeMenu").DropDownItems.OfType<ToolStripMenuItem>().First();
                Check(!button.Enabled, "SimHub starts disabled before status is available");
                var status = engine.Snapshot();
                status.Initialized = true; status.Playback = "stopped";
                foreach (string mode in new[] { "simhub", "actual_positions", "center" })
                {
                    status.Mode = mode; main.UpdateStatus(status);
                    Equal(mode == "center" ? Color.Firebrick : Color.ForestGreen, button.BackColor, "SimHub color follows the confirmed mode");
                    Check(button.Enabled, "SimHub is enabled in each idle mode");
                }
                for (int reason = 0; reason < 5; reason++)
                {
                    status.Initialized = reason != 0; status.Busy = reason == 1;
                    status.Maintenance = reason == 2; status.Analysis = reason == 3;
                    status.Playback = reason == 4 ? "playing" : "stopped";
                    main.UpdateStatus(status);
                    Check(!button.Enabled && button.Enabled == menu.Enabled, "SimHub follows the mode menu interlock " + reason);
                }
                engine.Bus.Connect(b => new VirtualWire(b.Axes));
                var initialized = typeof(Engine).GetField("initialized", BindingFlags.Instance | BindingFlags.NonPublic);
                initialized.SetValue(engine, true);
                server.Start();
                try
                {
                    Action<string> toggle = expected => {
                        var task = (Task)typeof(MainForm).GetMethod("ToggleSimHub", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(main, null);
                        UiUntil(() => task.IsCompleted, "SimHub mode command completes");
                        task.GetAwaiter().GetResult();
                        UiUntil(() => !engine.Snapshot().Busy, "Center movement finishes on virtual drives");
                        main.UpdateStatus(engine.Snapshot());
                        Equal(expected, engine.Snapshot().Mode, "SimHub sends the expected mode over IPC");
                        Equal(expected == "center" ? Color.Firebrick : Color.ForestGreen, button.BackColor, "Color follows the IPC result");
                    };
                    engine.Handle(new Request { Operation = "mode", Mode = "center" });
                    UiUntil(() => !engine.Snapshot().Busy, "Initial center movement finishes");
                    main.UpdateStatus(engine.Snapshot());
                    toggle("simhub"); // Defined fallback when the HMI starts inactive.
                    foreach (string active in new[] { "actual_positions", "simhub" })
                    {
                        engine.Handle(new Request { Operation = "mode", Mode = active });
                        main.UpdateStatus(engine.Snapshot());
                        toggle("center"); toggle(active);
                    }
                    typeof(MainForm).GetMethod("UpdateInitializationControls", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(main, new object[] { false, false });
                    Check(!button.Enabled && !menu.Enabled, "Lost Com connection disables SimHub and the menu together");
                }
                finally { initialized.SetValue(engine, false); }
            }
        }
    }
}
