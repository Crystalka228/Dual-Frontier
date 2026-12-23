using System;
using System.Collections.Generic;
using System.Text;

namespace DualFrontier.DevBridge;

/// <summary>
/// The last lines the engine wrote, bounded in number and length. Any thread may use it; its lock is a
/// leaf, because a line can come from any place that holds locks of its own.
/// </summary>
internal sealed class LogLines
{
    internal const int MaxLines = 2000;
    internal const int MaxLineLength = 1024;
    internal const string CutMark = " [...]";

    private readonly object _lock = new();
    private readonly Queue<string> _lines = new();

    /// <summary>Keeps a finished line and drops the oldest one when there are too many.</summary>
    public void Add(string line)
    {
        lock (_lock)
        {
            if (_lines.Count == MaxLines)
                _lines.Dequeue();
            _lines.Enqueue(line);
        }
    }

    /// <summary>
    /// The last <paramref name="maxLines"/> lines that contain <paramref name="filter"/>, oldest first,
    /// each ended by a line feed.
    /// </summary>
    public string Tail(uint maxLines, string filter)
    {
        var found = new List<string>();
        lock (_lock)
        {
            foreach (string line in _lines)
            {
                if (line.Contains(filter, StringComparison.Ordinal))
                    found.Add(line);
            }
        }

        var text = new StringBuilder();
        for (int i = (int)Math.Max(0, found.Count - (long)maxLines); i < found.Count; i++)
            text.Append(found[i]).Append('\n');
        return text.ToString();
    }
}
