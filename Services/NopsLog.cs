using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace XplorerCheatEditorWinForms.Services
{
    /// <summary>
    /// Keeps the last lines NOPS printed. NOPS exits with 0 even when a dump fails
    /// (e.g. "There was no data for a long time! 0 bytes were read!"), so a dump is checked
    /// by its output file, and on failure these lines explain why.
    /// </summary>
    internal sealed class NopsLog
    {
        private const int MaxLines = 12;
        private readonly Queue<string> _lines = new();
        private readonly object _lock = new();

        public Action<string> Wrap(Action<string>? inner) => line =>
        {
            lock (_lock)
            {
                if (!string.IsNullOrWhiteSpace(line))
                {
                    _lines.Enqueue(line.Trim());
                    while (_lines.Count > MaxLines)
                        _lines.Dequeue();
                }
            }
            inner?.Invoke(line);
        };

        public string Tail()
        {
            lock (_lock)
                return string.Join(Environment.NewLine, _lines);
        }

        /// <summary>Null when the file exists with the expected size, otherwise an error message.</summary>
        public static string? CheckDump(string path, int expectedSize, string what, NopsLog log)
        {
            long size = File.Exists(path) ? new FileInfo(path).Length : -1;
            if (size == expectedSize)
                return null;

            string problem = size < 0
                ? $"NOPS finished, but did not write {what}."
                : $"NOPS wrote {what} with {size:N0} bytes instead of {expectedSize:N0}.";

            string tail = log.Tail();
            return problem
                + Environment.NewLine + Environment.NewLine
                + "Check that the PS1 is running Unirom and the cable / COM port are connected, then try again."
                + (tail.Length > 0 ? Environment.NewLine + Environment.NewLine + "Last NOPS output:" + Environment.NewLine + tail : "");
        }
    }
}
