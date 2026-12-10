using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

using Elsa.Common.Logging;
using Elsa.Jobs.Common;
using Elsa.Smtp.Core;

namespace Elsa.Jobs.NightlyShells
{
    /// <summary>
    /// Kazdou noc spusti vsechny PowerShell (.ps1) a cmd (.cmd/.bat) skripty
    /// z adresare C:\Elsa\NightlyShells v abecednim poradi podle nazvu souboru,
    /// jejich vystupy zapise do logu v podadresari Logs a pripadne chyby
    /// posle souhrnnym mailem (stejne jako LogReaderJob).
    /// </summary>
    public class NightlyShellsJob : IExecutableJob
    {
        private const string SCRIPTS_DIRECTORY = @"C:\Elsa\NightlyShells";
        private const string LOG_DIRECTORY_NAME = "Logs";
        private const int LOG_RETENTION_DAYS = 90;
        private const string ERROR_MAIL_RECIPIENT = "mtecl.prg@gmail.com";
        private static readonly TimeSpan SCRIPT_TIMEOUT = TimeSpan.FromMinutes(30);

        private readonly ILog _log;
        private readonly ShellScriptRunner _runner;
        private readonly IMailSender _mailSender;

        public NightlyShellsJob(ILog log, ShellScriptRunner runner, IMailSender mailSender)
        {
            _log = log;
            _runner = runner;
            _mailSender = mailSender;
        }

        public void Run(string customDataJson)
        {
            if (!Directory.Exists(SCRIPTS_DIRECTORY))
            {
                Directory.CreateDirectory(SCRIPTS_DIRECTORY);
                _log.Info($"NightlyShells: adresar {SCRIPTS_DIRECTORY} neexistoval, byl vytvoren. Neni co spoustet.");
                return;
            }

            var scripts = Directory.GetFiles(SCRIPTS_DIRECTORY)
                .Where(ShellScriptRunner.IsSupported)
                .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var logDirectory = Path.Combine(SCRIPTS_DIRECTORY, LOG_DIRECTORY_NAME);
            Directory.CreateDirectory(logDirectory);
            CleanupOldLogs(logDirectory);

            if (scripts.Count == 0)
            {
                _log.Info($"NightlyShells: v adresari {SCRIPTS_DIRECTORY} nejsou zadne skripty");
                return;
            }

            var startDt = DateTime.Now;
            var logFile = Path.Combine(logDirectory, $"NightlyShells_{startDt:yyyyMMdd_HHmmss}.log");
            _log.Info($"NightlyShells: nalezeno {scripts.Count} skriptu, vystup se zapisuje do {logFile}");

            var reports = new List<ScriptReport>();

            using (var writer = new StreamWriter(logFile, false, new UTF8Encoding(true)) { AutoFlush = true })
            {
                writer.WriteLine($"NightlyShells - start {startDt:yyyy-MM-dd HH:mm:ss}, skriptu: {scripts.Count}");

                foreach (var script in scripts)
                {
                    var report = new ScriptReport(Path.GetFileName(script));
                    reports.Add(report);

                    writer.WriteLine();
                    writer.WriteLine(new string('=', 80));
                    writer.WriteLine($"{DateTime.Now:HH:mm:ss} >>> {report.Name}");
                    writer.WriteLine(new string('=', 80));

                    _log.Info($"NightlyShells: spoustim {report.Name}");

                    try
                    {
                        report.Result = _runner.Run(script, SCRIPT_TIMEOUT, line =>
                        {
                            writer.WriteLine(line);
                            report.AcceptLine(line);
                        });

                        writer.WriteLine($"{DateTime.Now:HH:mm:ss} <<< {report.Name}: {report.Result}");
                        _log.Info($"NightlyShells: {report.Name} - {report.Result}");
                    }
                    catch (Exception ex)
                    {
                        // Selhani jednoho skriptu nesmi zastavit ostatni
                        report.Exception = ex;
                        writer.WriteLine($"{DateTime.Now:HH:mm:ss} <<< {report.Name}: VYJIMKA PRI SPUSTENI");
                        writer.WriteLine(ex.ToString());
                        _log.Error($"NightlyShells: spusteni {report.Name} selhalo", ex);
                    }
                }

                var failedCount = reports.Count(r => r.Failed);

                writer.WriteLine();
                writer.WriteLine(new string('=', 80));
                writer.WriteLine($"NightlyShells - konec {DateTime.Now:yyyy-MM-dd HH:mm:ss}, uspesne: {reports.Count - failedCount}, chybne: {failedCount}");

                if (failedCount > 0)
                {
                    writer.WriteLine($"Chybne skripty: {string.Join(", ", reports.Where(r => r.Failed).Select(r => r.Name))}");
                }
            }

            SendErrorMail(reports, startDt, logFile);

            var failed = reports.Where(r => r.Failed).Select(r => r.Name).ToList();
            if (failed.Count > 0)
            {
                throw new InvalidOperationException(
                    $"NightlyShells: selhalo {failed.Count} z {reports.Count} skriptu ({string.Join(", ", failed)}). Detail v {logFile}");
            }
        }

        private void SendErrorMail(List<ScriptReport> reports, DateTime startDt, string logFile)
        {
            var problems = reports.Where(r => r.HasProblem).ToList();
            if (problems.Count == 0)
            {
                _log.Info("NightlyShells: zadne chyby, mail se neposila");
                return;
            }

            var failedCount = problems.Count(p => p.Failed);

            var sb = new StringBuilder();
            sb.AppendLine($"Noční skripty {startDt:dd/MM HH:mm} - {DateTime.Now:dd/MM HH:mm}: spuštěno {reports.Count}, selhalo {failedCount}, s chybovým výstupem {problems.Count - failedCount}.");
            sb.AppendLine($"Kompletní log: {logFile}");

            foreach (var report in problems)
            {
                sb.AppendLine();
                sb.AppendLine(new string('-', 60));
                sb.AppendLine($"{report.Name}: {DescribeState(report)}");

                if (report.Exception != null)
                {
                    sb.AppendLine($"Výjimka: {report.Exception.Message}");
                }

                if (report.ErrorLinesCount > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine($"Chybový výstup ({report.ErrorLinesCount} řádků):");
                    foreach (var line in report.ErrorLines)
                    {
                        sb.Append('\t').AppendLine(line);
                    }

                    if (report.ErrorLinesCount > report.ErrorLines.Count)
                    {
                        sb.AppendLine($"\t... a dalších {report.ErrorLinesCount - report.ErrorLines.Count} řádků v logu");
                    }
                }

                if (report.Failed && report.LastOutputLines.Any())
                {
                    sb.AppendLine();
                    sb.AppendLine("Poslední řádky výstupu:");
                    foreach (var line in report.LastOutputLines)
                    {
                        sb.Append('\t').AppendLine(line);
                    }
                }
            }

            try
            {
                _log.Info($"NightlyShells: odesilam mail s chybami ({problems.Count} skriptu)");
                _mailSender.Send(SenderMailboxType.SystemRobot, ERROR_MAIL_RECIPIENT, $"ELSA Noční skripty - chyby ({problems.Count} z {reports.Count})", sb.ToString());
                _log.Info("NightlyShells: mail odeslan");
            }
            catch (Exception ex)
            {
                // Selhani mailu nesmi zakryt vysledek skriptu
                _log.Error("NightlyShells: odeslani mailu s chybami selhalo", ex);
            }
        }

        private static string DescribeState(ScriptReport report)
        {
            if (report.Exception != null)
            {
                return "NESPUŠTĚN (výjimka)";
            }

            if (report.Result.TimedOut)
            {
                return $"PŘEKROČEN ČASOVÝ LIMIT ({SCRIPT_TIMEOUT}), proces ukončen";
            }

            if (report.Result.ExitCode != 0)
            {
                return $"SELHAL, exit code {report.Result.ExitCode}, doba běhu {report.Result.Duration:hh\\:mm\\:ss}";
            }

            return $"doběhl (exit code 0), ale zapsal do chybového výstupu, doba běhu {report.Result.Duration:hh\\:mm\\:ss}";
        }

        private void CleanupOldLogs(string logDirectory)
        {
            var limit = DateTime.Now.AddDays(-LOG_RETENTION_DAYS);

            foreach (var file in Directory.GetFiles(logDirectory, "NightlyShells_*.log"))
            {
                try
                {
                    if (File.GetLastWriteTime(file) < limit)
                    {
                        File.Delete(file);
                    }
                }
                catch (Exception ex)
                {
                    _log.Error($"NightlyShells: nepodarilo se smazat stary log {file}", ex);
                }
            }
        }
    }
}
