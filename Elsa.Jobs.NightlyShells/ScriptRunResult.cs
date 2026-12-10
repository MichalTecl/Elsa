using System;

namespace Elsa.Jobs.NightlyShells
{
    public class ScriptRunResult
    {
        public ScriptRunResult(int? exitCode, bool timedOut, TimeSpan duration)
        {
            ExitCode = exitCode;
            TimedOut = timedOut;
            Duration = duration;
        }

        public int? ExitCode { get; }

        public bool TimedOut { get; }

        public TimeSpan Duration { get; }

        public bool Succeeded => !TimedOut && ExitCode == 0;

        public override string ToString()
        {
            var state = TimedOut ? "TIMEOUT" : $"exit code {ExitCode}";
            return $"{(Succeeded ? "OK" : "CHYBA")} ({state}, doba behu {Duration:hh\\:mm\\:ss})";
        }
    }
}
