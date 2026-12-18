using System;
using System.Diagnostics;
using System.Reflection;
using System.Windows.Forms;
using SimHub2SimRig.Com;

namespace SimHub2SimRig.Tests
{
    public static partial class TestProgram
    {
        static void TestThreadCleanup()
        {
            bool exited = false;
            EventHandler onExit = (sender, args) => exited = true;
            Application.ThreadExit += onExit;
            try
            {
                using (var form = new Form { ShowInTaskbar = false, Opacity = 0 })
                {
                    form.Show();
                    CleanupTestThread();
                    Check(form.IsDisposed, "Runner disposes remaining test forms on their owning thread");
                    Equal(0, Application.OpenForms.Count, "Runner leaves no open test forms");
                    Check(exited, "Runner releases the WinForms thread context before returning from Main");
                }
            }
            finally { Application.ThreadExit -= onExit; }
        }

        static void TestProcessExit()
        {
            var start = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,
                ConsoleLauncher.Quote(root) + " --shutdown-probe")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var process = Process.Start(start))
            {
                var output = process.StandardOutput.ReadToEndAsync();
                var error = process.StandardError.ReadToEndAsync();
                try
                {
                    Check(process.WaitForExit(30000), "Runner process exits after its final WinForms tests within 30 seconds");
                    Equal(0, process.ExitCode, "Runner shutdown probe succeeds: " + output.Result + error.Result);
                }
                finally
                {
                    if (!process.HasExited) { process.Kill(); process.WaitForExit(5000); }
                }
            }
        }
    }
}
