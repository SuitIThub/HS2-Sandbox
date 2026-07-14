using System;
using System.Diagnostics;
using System.IO;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Starts and stops a local reverse proxy process (e.g. Caddy) alongside the web server.
    /// The proxy terminates TLS and forwards plain HTTP to the web UI port.
    /// </summary>
    internal sealed class TimelineWebProxyLauncher : IDisposable
    {
        private Process? _process;
        private volatile bool _stopping;
        private DateTime _startedUtc;

        public bool IsRunning
        {
            get
            {
                try { return _process != null && !_process.HasExited; }
                catch { return false; }
            }
        }

        public void Start(TimelineWebProxySettings cfg)
        {
            if (IsRunning) return;

            string exe = (cfg.Exe ?? "").Trim();
            if (exe.Length == 0)
            {
                SandboxServices.Log.LogWarning(
                    "Timeline Web proxy: autostart enabled but no executable configured (Configuration Manager → Proxy executable).");
                return;
            }
            if (!File.Exists(exe))
            {
                SandboxServices.Log.LogWarning($"Timeline Web proxy: executable not found: {exe}");
                return;
            }

            // Resolve the Caddyfile: if configured, verify it exists and pass it explicitly so the
            // working directory no longer has to contain a Caddyfile (winget installs caddy.exe into a
            // Links folder that has none, which is why `caddy run` silently ran an empty config before).
            string caddyfile = (cfg.Caddyfile ?? "").Trim();
            if (caddyfile.Length > 0 && !File.Exists(caddyfile))
            {
                SandboxServices.Log.LogWarning($"Timeline Web proxy: Caddyfile not found: {caddyfile} (starting without --config).");
                caddyfile = "";
            }

            string workDir = (cfg.WorkingDir ?? "").Trim();
            if (workDir.Length == 0 || !Directory.Exists(workDir))
            {
                workDir = caddyfile.Length > 0 ? (Path.GetDirectoryName(caddyfile) ?? "") : "";
                if (workDir.Length == 0 || !Directory.Exists(workDir))
                    workDir = Path.GetDirectoryName(exe) ?? "";
            }

            string args = cfg.Args ?? "";
            if (caddyfile.Length > 0
                && args.IndexOf("--config", StringComparison.OrdinalIgnoreCase) < 0
                && args.IndexOf("-c ", StringComparison.OrdinalIgnoreCase) < 0)
            {
                args = (args.Trim() + " --config \"" + caddyfile + "\" --adapter caddyfile").Trim();
            }

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = args,
                    WorkingDirectory = workDir,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
                proc.OutputDataReceived += (_, e) => OnProxyLine(e.Data);
                proc.ErrorDataReceived += (_, e) => OnProxyLine(e.Data);
                proc.Exited += OnProxyExited;
                proc.Start();
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();
                _process = proc;
                _startedUtc = DateTime.UtcNow;
                SandboxServices.Log.LogInfo(
                    $"Timeline Web proxy started: {Path.GetFileName(exe)} {psi.Arguments} (PID {proc.Id}, cwd {workDir})");
            }
            catch (Exception ex)
            {
                SandboxServices.Log.LogError($"Timeline Web proxy start failed: {ex.Message}");
                _process = null;
            }
        }

        public void Stop()
        {
            var proc = _process;
            _process = null;
            if (proc == null) return;
            _stopping = true;
            try
            {
                if (!proc.HasExited)
                {
                    proc.Kill();
                    proc.WaitForExit(3000);
                }
                SandboxServices.Log.LogInfo("Timeline Web proxy stopped.");
            }
            catch (Exception ex)
            {
                SandboxServices.Log.LogWarning($"Timeline Web proxy stop: {ex.Message}");
            }
            finally
            {
                try { proc.Dispose(); } catch { }
                _stopping = false;
            }
        }

        public void Dispose() => Stop();

        private void OnProxyLine(string? line)
        {
            if (string.IsNullOrEmpty(line)) return;
            // Caddy logs everything to stderr; only surface error lines in the BepInEx log.
            if (line!.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0)
                SandboxServices.Log.LogWarning($"Timeline Web proxy: {line}");
        }

        private void OnProxyExited(object? sender, EventArgs e)
        {
            if (_stopping) return;
            int code = 0;
            try { code = (sender as Process)?.ExitCode ?? 0; } catch { }
            bool quickExit = (DateTime.UtcNow - _startedUtc).TotalSeconds < 3;
            string hint = quickExit
                ? " It exited almost immediately, which usually means Caddy could not bind its port " +
                  "(the plugin's own Tunnel port may be using the same port — disable it when Caddy is autostarted) " +
                  "or could not load the Caddyfile."
                : " If its port is in use, another proxy instance may still be running.";
            SandboxServices.Log.LogWarning($"Timeline Web proxy exited unexpectedly (code {code}).{hint}");
        }
    }
}
