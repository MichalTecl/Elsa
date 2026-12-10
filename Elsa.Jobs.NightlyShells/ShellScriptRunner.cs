using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

using Elsa.Common.Logging;

namespace Elsa.Jobs.NightlyShells
{
    /// <summary>
    /// Spusti jeden PowerShell (.ps1) nebo cmd (.cmd/.bat) skript, preda jeho stdout/stderr
    /// po radcich do callbacku a hlida timeout.
    /// </summary>
    public class ShellScriptRunner
    {
        private static readonly TimeSpan STREAM_DRAIN_TIMEOUT = TimeSpan.FromSeconds(30);

        private readonly ILog _log;

        public ShellScriptRunner(ILog log)
        {
            _log = log;
        }

        public static bool IsSupported(string scriptPath)
        {
            var ext = Path.GetExtension(scriptPath);
            return IsPowerShell(ext) || IsCmd(ext);
        }

        public ScriptRunResult Run(string scriptPath, TimeSpan timeout, Action<string> writeLine)
        {
            var sync = new object();
            var finished = false;
            var stdoutClosed = new ManualResetEvent(false);
            var stderrClosed = new ManualResetEvent(false);

            void Write(string line)
            {
                lock (sync)
                {
                    // Po dokonceni uz muze byt cilovy writer zavreny (napr. vystup potomka po kill)
                    if (!finished)
                    {
                        writeLine(line);
                    }
                }
            }

            var stopwatch = Stopwatch.StartNew();

            using (stdoutClosed)
            using (stderrClosed)
            using (var process = new Process { StartInfo = CreateStartInfo(scriptPath) })
            {
                process.OutputDataReceived += (s, e) =>
                {
                    if (e.Data == null)
                    {
                        SafeSet(stdoutClosed);
                        return;
                    }

                    Write(e.Data);
                };

                process.ErrorDataReceived += (s, e) =>
                {
                    if (e.Data == null)
                    {
                        SafeSet(stderrClosed);
                        return;
                    }

                    Write($"[STDERR] {e.Data}");
                };

                process.Start();

                // Skript nesmi cekat na vstup (napr. "pause" nebo Read-Host)
                process.StandardInput.Close();

                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                var exited = process.WaitForExit((int)Math.Min(int.MaxValue, timeout.TotalMilliseconds));
                if (!exited)
                {
                    Write($"!!! Prekrocen casovy limit {timeout}, ukoncuji proces vcetne potomku");
                    KillProcessTree(process);
                }

                // Pockame na doteceni zbyvajiciho vystupu; pokud stream drzi otevreny nejaky
                // proces na pozadi spusteny skriptem, dal necekame.
                WaitHandle.WaitAll(new WaitHandle[] { stdoutClosed, stderrClosed }, STREAM_DRAIN_TIMEOUT);

                lock (sync)
                {
                    finished = true;
                }

                stopwatch.Stop();

                int? exitCode = null;
                if (exited)
                {
                    exitCode = process.ExitCode;
                }

                return new ScriptRunResult(exitCode, !exited, stopwatch.Elapsed);
            }
        }

        private static ProcessStartInfo CreateStartInfo(string scriptPath)
        {
            var ext = Path.GetExtension(scriptPath);
            var oemEncoding = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);

            var info = new ProcessStartInfo
            {
                WorkingDirectory = Path.GetDirectoryName(scriptPath) ?? string.Empty,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = oemEncoding,
                StandardErrorEncoding = oemEncoding
            };

            if (IsPowerShell(ext))
            {
                info.FileName = GetSystemExecutable(@"WindowsPowerShell\v1.0\powershell.exe");
                info.Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{scriptPath}\"";
            }
            else if (IsCmd(ext))
            {
                info.FileName = GetSystemExecutable("cmd.exe");
                info.Arguments = $"/d /c \"\"{scriptPath}\"\"";
            }
            else
            {
                throw new NotSupportedException($"Nepodporovany typ skriptu: {scriptPath}");
            }

            return info;
        }

        private static string GetSystemExecutable(string relativePath)
        {
            // 32bit proces (napr. AnyCPU exe s Prefer32Bit) by na 64bit Windows jinak spustil 32bit verzi
            // ze SysWOW64 s presmerovanym registrem a System32 - administrativni skripty by videly jiny system
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var systemDirectory = Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess ? "Sysnative" : "System32";

            return Path.Combine(windows, systemDirectory, relativePath);
        }

        private void KillProcessTree(Process process)
        {
            try
            {
                using (var killer = Process.Start(new ProcessStartInfo
                {
                    FileName = "taskkill.exe",
                    Arguments = $"/PID {process.Id} /T /F",
                    UseShellExecute = false,
                    CreateNoWindow = true
                }))
                {
                    killer?.WaitForExit(30000);
                }
            }
            catch (Exception ex)
            {
                _log.Error($"taskkill pro PID {process.Id} selhal", ex);
            }

            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                }
            }
            catch (Exception ex)
            {
                _log.Error($"Kill procesu {process.Id} selhal", ex);
            }
        }

        private static void SafeSet(ManualResetEvent evt)
        {
            try
            {
                evt.Set();
            }
            catch (ObjectDisposedException)
            {
                // Run uz skoncil
            }
        }

        private static bool IsPowerShell(string ext) => string.Equals(ext, ".ps1", StringComparison.OrdinalIgnoreCase);

        private static bool IsCmd(string ext) =>
            string.Equals(ext, ".cmd", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ext, ".bat", StringComparison.OrdinalIgnoreCase);
    }
}
