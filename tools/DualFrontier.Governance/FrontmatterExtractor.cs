namespace DualFrontier.Governance;

/// <summary>
/// Extracts the YAML frontmatter block from a Markdown document's full text.
///
/// Non-README documents carry the block at the TOP: the first non-blank line is a
/// <c>---</c> fence, terminated by the next <c>---</c>. README.md documents carry it
/// at END-of-file, so that GitHub's front page opens with the H1 title; the extractor
/// reads the LAST <c>---</c>-delimited block. A leading UTF-8 BOM is tolerated.
/// </summary>
public static class FrontmatterExtractor
{
    /// <summary>True when the path's leaf is <c>README.md</c> (end-of-file placement class).</summary>
    public static bool IsReadmeClass(string path) =>
        string.Equals(Path.GetFileName(path), "README.md", StringComparison.OrdinalIgnoreCase);

    /// <summary>The lines of a document, with one EOL form and no leading BOM, so the fence comparison is exact.</summary>
    public static string[] Lines(string text) =>
        text.Replace("\r\n", "\n").TrimStart('\uFEFF').Split('\n');

    /// <summary>
    /// Returns the frontmatter body (the text between the fences), or <c>null</c>
    /// when absent. <paramref name="endOfFile"/> selects the README EOF block.
    /// </summary>
    public static string? Extract(string text, bool endOfFile)
    {
        string[] lines = Lines(text);
        return Locate(lines, endOfFile) is var (open, close)
            ? string.Join("\n", lines[(open + 1)..close])
            : null;
    }

    /// <summary>The indexes of the two fence lines of the block, or null when there is none.</summary>
    public static (int Open, int Close)? Locate(IReadOnlyList<string> lines, bool endOfFile)
    {
        // Only the first non-blank line may open a top block, only the last may close an end block.
        int step = endOfFile ? -1 : 1;
        int edge = endOfFile ? lines.Count - 1 : 0;
        while (edge >= 0 && edge < lines.Count && lines[edge].Trim().Length == 0)
        {
            edge += step;
        }

        if (edge < 0 || edge >= lines.Count || lines[edge].Trim() != "---")
        {
            return null;
        }

        for (int i = edge + step; i >= 0 && i < lines.Count; i += step)
        {
            if (lines[i].Trim() == "---")
            {
                return endOfFile ? (i, edge) : (edge, i);
            }
        }

        return null;
    }
}
