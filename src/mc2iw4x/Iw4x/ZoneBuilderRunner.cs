using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace Mc2Iw4x.Iw4x
{
    /// <summary>
    /// Runs iw4x.exe -zonebuilder safely with automatic localization.txt overflow protection
    /// (MW2's 4096-byte localization.txt buffer otherwise overflows into sys_cmdline and wipes +commands).
    /// </summary>
    public static class ZoneBuilderRunner
    {
        public static bool IsIw4xRunning()
        {
            return Process.GetProcessesByName("iw4x").Length > 0;
        }

        public static int RunCommand(string iw4xDir, string command, Action<string> log = null, CancellationToken ct = default)
        {
            string exePath = Path.Combine(iw4xDir, "iw4x.exe");
            if (!File.Exists(exePath))
                throw new FileNotFoundException("iw4x.exe not found in " + iw4xDir, exePath);

            string locPath = Path.Combine(iw4xDir, "localization.txt");
            byte[] origLocBytes = File.Exists(locPath) ? File.ReadAllBytes(locPath) : null;

            try
            {
                // Preserve first line (language, e.g. "english" or "russian") while keeping file well under 4096 bytes
                if (origLocBytes != null && origLocBytes.Length > 256)
                {
                    string firstLine = Encoding.UTF8.GetString(origLocBytes).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "english";
                    File.WriteAllText(locPath, firstLine.Trim() + "\r\n", Encoding.ASCII);
                }

                var psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = "-zonebuilder -stdout +" + command,
                    WorkingDirectory = iw4xDir,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                log?.Invoke($"> iw4x.exe -zonebuilder +{command}");
                using (var proc = new Process { StartInfo = psi })
                {
                    proc.OutputDataReceived += (s, e) =>
                    {
                        if (string.IsNullOrEmpty(e.Data)) return;
                        if (e.Data.Contains("Zone '") || e.Data.Contains("Building zone") || e.Data.Contains("Dumping zone") ||
                            e.Data.Contains("Linking") || e.Data.Contains("Saving") || e.Data.Contains("Compressing") ||
                            e.Data.Contains("ERROR") || e.Data.Contains("Critical") || e.Data.Contains("Failed"))
                            log?.Invoke("  [ZB] " + e.Data);
                    };
                    proc.ErrorDataReceived += (s, e) =>
                    {
                        if (!string.IsNullOrEmpty(e.Data)) log?.Invoke("  [ZB-ERR] " + e.Data);
                    };
                    proc.Start();
                    proc.BeginOutputReadLine();
                    proc.BeginErrorReadLine();

                    while (!proc.WaitForExit(150))
                    {
                        if (ct.IsCancellationRequested)
                        {
                            try { proc.Kill(); } catch { }
                            ct.ThrowIfCancellationRequested();
                        }
                    }
                    proc.WaitForExit();
                    log?.Invoke($"  [ZB] Exit code: {proc.ExitCode}");
                    return proc.ExitCode;
                }
            }
            finally
            {
                if (origLocBytes != null)
                {
                    try { File.WriteAllBytes(locPath, origLocBytes); } catch { }
                }
            }
        }

        public static void CleanupTempFiles(string iw4xDir, string mapName, Action<string> log = null)
        {
            string[] paths = {
                Path.Combine(iw4xDir, "mods", mapName + "_src"),
                Path.Combine(iw4xDir, "userraw", "dump"),
                Path.Combine(iw4xDir, "zonebuilder_out"),
                Path.Combine(iw4xDir, "zone_source", mapName + ".csv"),
                Path.Combine(iw4xDir, "zone_source", mapName + "_load.csv")
            };
            foreach (string p in paths)
            {
                try
                {
                    if (Directory.Exists(p)) Directory.Delete(p, true);
                    else if (File.Exists(p)) File.Delete(p);
                }
                catch (Exception ex)
                {
                    log?.Invoke($"  [WARN] Could not remove temp path {p}: {ex.Message}");
                }
            }
        }
    }
}
