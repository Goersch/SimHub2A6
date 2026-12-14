using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace SimHub2SimRig.Accelerometer
{
    public sealed class FirmwareTool : IDisposable
    {
        volatile bool cancelled;
        readonly object gate = new object();
        Process active;
        // Windows command-line quoting, without a shell or executable strings.
        public static string Quote(string value)
        {
            var result = new StringBuilder("\""); int slashes = 0;
            foreach (char c in value)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"') result.Append('\\', slashes * 2 + 1);
                else result.Append('\\', slashes);
                result.Append(c); slashes = 0;
            }
            return result.Append('\\', slashes * 2).Append('"').ToString();
        }
        public static string DiscoverCli(string configured)
        {
            if (!string.IsNullOrWhiteSpace(configured)) return configured;
            foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                if (string.IsNullOrWhiteSpace(directory)) continue;
                string path = Path.Combine(directory.Trim('"'), "arduino-cli.exe"); if (File.Exists(path)) return path;
            }
            string bundled = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Arduino IDE", "resources", "app", "lib", "backend", "resources", "arduino-cli.exe");
            return File.Exists(bundled) ? bundled : "arduino-cli.exe";
        }
        void Run(string cli, string[] arguments, Action<string> output)
        {
            if (cancelled) throw new OperationCanceledException();
            var quoted = new string[arguments.Length]; for (int i = 0; i < arguments.Length; i++) quoted[i] = Quote(arguments[i]);
            using (var process = new Process { StartInfo = new ProcessStartInfo(cli, string.Join(" ", quoted)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true } })
            {
                process.OutputDataReceived += (s, e) => { if (e.Data != null) output(e.Data); };
                process.ErrorDataReceived += (s, e) => { if (e.Data != null) output(e.Data); };
                lock (gate) { if (cancelled) throw new OperationCanceledException(); process.Start(); active = process; }
                try
                {
                    process.BeginOutputReadLine(); process.BeginErrorReadLine();
                    while (!process.WaitForExit(200)) if (cancelled) { process.Kill(); throw new OperationCanceledException(); }
                    process.WaitForExit(); // drain redirected output callbacks
                    if (cancelled) throw new OperationCanceledException();
                    if (process.ExitCode != 0) throw new AcquisitionException("firmware_failed");
                }
                finally { lock (gate) active = null; }
            }
        }
        // This method is called only from the operator's firmware button.
        public void CompileAndUpload(string root, string cli, string fqbn, string port, Action<string> output, Action<bool> stage)
        {
            if (string.IsNullOrWhiteSpace(port)) throw new AcquisitionException("select_port");
            if (string.IsNullOrWhiteSpace(fqbn)) throw new AcquisitionException("select_board");
            string sketch = Path.Combine(root, "Accelerometer", "Firmware", "Accelerometer");
            string build = Path.Combine(root, "Accelerometer", "Firmware", "build");
            Directory.CreateDirectory(build);
            stage(false);
            Run("powershell.exe", new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(root, "Accelerometer", "Firmware", "Prepare-Firmware.ps1") }, output);
            Run(cli, new[] { "compile", "--fqbn", fqbn, "--build-path", build, sketch }, output);
            if (cancelled) throw new OperationCanceledException();
            stage(true);
            Run(cli, new[] { "upload", "--fqbn", fqbn, "--port", port, "--input-dir", build, sketch }, output);
        }
        public void Dispose()
        {
            cancelled = true;
            lock (gate) if (active != null)
                try { if (!active.HasExited) active.Kill(); } catch (InvalidOperationException) { }
        }
    }
}
