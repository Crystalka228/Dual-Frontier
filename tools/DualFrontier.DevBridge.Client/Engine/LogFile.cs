using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
namespace DualFrontier.DevBridge.Client.Engine;

/// <summary>Reads the end of a log that a process may still be writing, or wrote before it died.</summary>
public static class LogFile
{
    private const int Window = 256 * 1024;

    /// <summary>The last lines of the file, oldest first; empty when there is no file.</summary>
    public static IReadOnlyList<string> Tail(string path, int maxLines, string? filter = null)
    {
        if (maxLines <= 0 || !File.Exists(path))
        {
            return Array.Empty<string>();
        }

        string text;
        using (FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            bool cut = stream.Length > Window;
            if (cut)
            {
                stream.Seek(-Window, SeekOrigin.End);
            }

            using StreamReader reader = new(stream, Encoding.UTF8);
            text = reader.ReadToEnd();
            if (cut)
            {
                text = text[(text.IndexOf('\n') + 1)..];
            }
        }

        string[] lines = text.Split('\n');
        List<string> kept = new();
        for (int i = lines.Length - 1; i >= 0 && kept.Count < maxLines; i--)
        {
            string line = lines[i].TrimEnd('\r');
            bool last = i == lines.Length - 1;
            if ((last && line.Length == 0) || (!string.IsNullOrEmpty(filter) && !line.Contains(filter, StringComparison.Ordinal)))
            {
                continue;
            }

            kept.Add(line);
        }

        kept.Reverse();
        return kept;
    }
}
