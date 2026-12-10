using System;
using System.Collections.Generic;

namespace Elsa.Jobs.NightlyShells
{
    /// <summary>
    /// Shrnuti behu jednoho skriptu pro souhrnny mail s chybami.
    /// </summary>
    public class ScriptReport
    {
        private const string STDERR_PREFIX = "[STDERR] ";
        private const int MAX_ERROR_LINES = 30;
        private const int TAIL_LINES = 15;

        private readonly List<string> _errorLines = new List<string>();
        private readonly Queue<string> _tail = new Queue<string>();

        public ScriptReport(string name)
        {
            Name = name;
        }

        public string Name { get; }

        public ScriptRunResult Result { get; set; }

        public Exception Exception { get; set; }

        public int ErrorLinesCount { get; private set; }

        public IReadOnlyList<string> ErrorLines => _errorLines;

        public IEnumerable<string> LastOutputLines => _tail;

        public bool Failed => Exception != null || Result == null || !Result.Succeeded;

        public bool HasProblem => Failed || ErrorLinesCount > 0;

        public void AcceptLine(string line)
        {
            if (line.StartsWith(STDERR_PREFIX, StringComparison.Ordinal))
            {
                ErrorLinesCount++;
                if (_errorLines.Count < MAX_ERROR_LINES)
                {
                    _errorLines.Add(line.Substring(STDERR_PREFIX.Length));
                }

                return;
            }

            _tail.Enqueue(line);
            while (_tail.Count > TAIL_LINES)
            {
                _tail.Dequeue();
            }
        }
    }
}
