using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace DualFrontier.Governance;

/// <summary>A run of consecutive lines that one paragraph, list item, table row or heading holds.</summary>
public sealed record ProseBlock(int FirstLine, string Text)
{
    /// <summary>The 1-based line of the document that holds the character at <paramref name="offset"/>.</summary>
    public int LineAt(int offset) => FirstLine + Text.AsSpan(0, offset).Count('\n');
}

/// <summary>
/// One Markdown document as its statements in force: the blocks a gate may hold to
/// the tree, and the section targets the document offers. Not read, because none of
/// it claims anything about the tree as it is now:
/// <list type="bullet">
/// <item>the frontmatter block;</item>
/// <item>fenced and indented code blocks;</item>
/// <item>a change history: the section under a heading that begins <c>Change history</c>
///   or <c>Version history</c> (a section number aside), and the list under a line that is
///   only <c>**Version history:**</c> or <c>**Change history:**</c>. A heading that joins
///   the history to something else (<c>Amendment and change history</c>) heads law too,
///   so there only the table rows are passed over.</item>
/// </list>
/// Headings are section targets wherever they stand outside code.
/// </summary>
public sealed class MarkdownProse
{
    private static readonly Regex Fence = new(@"^\s*(?:>\s*)*(?<run>`{3,}(?=[^`]*$)|~{3,})(?<rest>.*)$");
    private static readonly Regex Heading = new(@"^ {0,3}(?:>\s*)*(?<hashes>#{1,6})(?:[ \t]+(?<title>.*?))??(?:[ \t]+#+)?[ \t]*$");
    private static readonly Regex Underline = new(@"^ {0,3}(?<run>=+|-+)[ \t]*$");
    private static readonly Regex ListItem = new(@"^\s*(?:[-*+]|\d+[.)])\s");
    private static readonly Regex Indented = new(@"^(?: {4}|\t)");
    private static readonly Regex HistoryLabel = new(@"^\s*\*\*(?:version|change) history:?\*\*:?\s*$", RegexOptions.IgnoreCase);
    private static readonly Regex SectionNumber = new(@"^[*_\s]*(?:\u00a7\s*)?(?:\d+(?:\.\d+)*\.?)?[\s\u2014\u2013:-]*");
    private static readonly Regex HtmlAnchor = new(@"<a\s+(?:id|name)\s*=\s*[""'](?<id>[^""']+)[""']");

    private readonly List<ProseBlock> _blocks = new();
    private readonly HashSet<string> _anchors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _slugs = new(StringComparer.Ordinal);

    /// <summary>The blocks that are read, in document order.</summary>
    public IReadOnlyList<ProseBlock> Blocks => _blocks;

    /// <summary>The fragments that lead somewhere in this document: the heading slugs and the written anchors.</summary>
    public IReadOnlySet<string> Anchors => _anchors;

    public static MarkdownProse Read(string text, bool frontmatterAtEnd)
    {
        var prose = new MarkdownProse();
        prose.Scan(FrontmatterExtractor.Lines(text), frontmatterAtEnd);
        return prose;
    }

    private void Scan(string[] lines, bool frontmatterAtEnd)
    {
        (int Open, int Close) front = FrontmatterExtractor.Locate(lines, frontmatterAtEnd) ?? (-1, -1);
        var block = new List<string>();
        int blockStart = 0;
        string? fence = null;
        int historyLevel = 0, mixedLevel = 0;
        bool historyList = false, inList = false, indentedCode = false, afterBlank = true;

        void Flush()
        {
            if (block.Count > 0)
            {
                _blocks.Add(new ProseBlock(blockStart, string.Join("\n", block)));
                block.Clear();
            }
        }

        void Take(int index, string line)
        {
            if (block.Count == 0)
            {
                blockStart = index + 1;
            }

            block.Add(line);
        }

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (i >= front.Open && i <= front.Close)
            {
                Flush();
                continue;
            }

            // Every line passes here, so each pattern is tried only on a line that holds its literal.
            bool fencing = line.Contains("```", StringComparison.Ordinal) || line.Contains("~~~", StringComparison.Ordinal);
            if (fence is not null)
            {
                Match close = fencing ? Fence.Match(line) : Match.Empty;
                if (close.Success && close.Groups["run"].Value.StartsWith(fence, StringComparison.Ordinal)
                    && close.Groups["rest"].Value.Trim().Length == 0)
                {
                    fence = null;
                }

                continue;
            }

            if (fencing && Fence.Match(line) is { Success: true } open)
            {
                Flush();
                fence = open.Groups["run"].Value;
                continue;
            }

            if (line.Trim().Length == 0)
            {
                Flush();
                afterBlank = true;
                continue;
            }

            bool indented = Indented.IsMatch(line);
            if (indented && !inList && (afterBlank || indentedCode))
            {
                indentedCode = true;
                afterBlank = false;
                continue;
            }

            indentedCode = false;
            bool item = ListItem.IsMatch(line);
            if (item)
            {
                inList = true;
            }
            else if (!indented && afterBlank)
            {
                inList = false;
            }

            afterBlank = false;

            Match heading = line.Contains('#') ? Heading.Match(line) : Match.Empty;
            string bare = line.TrimStart();
            Match underline = bare.StartsWith('=') || bare.StartsWith('-') ? Underline.Match(line) : Match.Empty;
            bool setext = !heading.Success && underline.Success && block.Count > 0 && !IsStructure(block[0]);
            if (heading.Success || setext)
            {
                int level = heading.Success ? heading.Groups["hashes"].Length
                    : underline.Groups["run"].Value[0] == '=' ? 1 : 2;
                string title = heading.Success ? heading.Groups["title"].Value : string.Join(" ", block.Select(l => l.Trim()));
                Flush();
                AddHeading(title);

                historyLevel = level <= historyLevel ? 0 : historyLevel;
                mixedLevel = level <= mixedLevel ? 0 : mixedLevel;
                historyList = false;
                string named = SectionNumber.Replace(title, string.Empty, 1).ToLowerInvariant();
                if (historyLevel == 0 && (named.StartsWith("change history", StringComparison.Ordinal)
                    || named.StartsWith("version history", StringComparison.Ordinal)))
                {
                    historyLevel = level;
                }
                else if (mixedLevel == 0 && (named.Contains("change history") || named.Contains("version history")))
                {
                    mixedLevel = level;
                }

                if (historyLevel == 0 && heading.Success)
                {
                    Take(i, line);
                    Flush();
                }

                continue;
            }

            if (bare.StartsWith("**", StringComparison.Ordinal) && HistoryLabel.IsMatch(line))
            {
                Flush();
                historyList = true;
                continue;
            }

            historyList = historyList && (item || char.IsWhiteSpace(line[0]));
            bool row = bare.StartsWith('|');
            if (historyLevel > 0 || historyList || (row && mixedLevel > 0))
            {
                Flush();
                continue;
            }

            if (row || item)
            {
                Flush();
            }

            if (line.Contains("<a", StringComparison.Ordinal))
            {
                _anchors.UnionWith(HtmlAnchor.Matches(MaskCode(line)).Select(m => m.Groups["id"].Value));
            }

            Take(i, line);
            if (row)
            {
                Flush();
            }
        }

        Flush();
    }

    private static bool IsStructure(string line) =>
        ListItem.IsMatch(line) || line.TrimStart().StartsWith('|') || line.TrimStart().StartsWith('>');

    // A repeated slug takes -1, -2, ... and steps over a number a heading has taken by its own text.
    private void AddHeading(string title)
    {
        string slug = Slug(title);
        string unique = slug;
        while (_slugs.ContainsKey(unique))
        {
            unique = $"{slug}-{++_slugs[slug]}";
        }

        _slugs[unique] = 0;
        _anchors.Add(unique);
    }

    /// <summary>
    /// The block with every inline code span, its backticks included, filled with
    /// <c>x</c>. Offsets and line breaks stay, so a position found here is a position
    /// in the block. A run of backticks with no equal run after it is literal text.
    /// </summary>
    public static string MaskCode(string text)
    {
        char[] masked = text.ToCharArray();
        foreach ((int start, int length, _) in CodeSpans(text))
        {
            for (int i = start; i < start + length; i++)
            {
                masked[i] = masked[i] == '\n' ? '\n' : 'x';
            }
        }

        return new string(masked);
    }

    private static IEnumerable<(int Start, int Length, int Ticks)> CodeSpans(string text)
    {
        int Run(int at)
        {
            int end = at;
            while (end < text.Length && text[end] == '`')
            {
                end++;
            }

            return end - at;
        }

        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\')
            {
                i++;
                continue;
            }

            if (text[i] != '`')
            {
                continue;
            }

            int ticks = Run(i);
            int next = text.IndexOf('`', i + ticks);
            while (next >= 0 && Run(next) != ticks)
            {
                next = text.IndexOf('`', next + Run(next));
            }

            if (next >= 0)
            {
                yield return (i, next + ticks - i, ticks);
                i = next + ticks - 1;
            }
            else
            {
                i += ticks - 1;
            }
        }
    }

    private const int LongestRendered = 2000;

    private static readonly Regex InlineLink = new(@"!?\[(?<text>(?:[^\[\]]|\[[^\[\]]*\])*)\](?:\((?:[^()]|\([^()]*\))*\)|\[[^\]]*\])");
    private static readonly Regex HtmlTag = new(@"</?[A-Za-z][^>]*>");
    private static readonly Regex Emphasis = new(@"(?<![\p{L}\p{N}_])(_{1,2})(?=\S)(?<text>.+?)(?<=\S)\1(?![\p{L}\p{N}_])");

    /// <summary>
    /// The fragment GitHub gives a heading: the text as rendered, lower-cased, with
    /// everything but letters, marks, digits, connectors, hyphens and spaces removed,
    /// and each space turned into a hyphen. Code spans keep their content as written.
    /// </summary>
    public static string Slug(string heading)
    {
        // Code is set aside first: what looks like a tag or a link inside it is text.
        var code = new List<string>();
        var rendered = new StringBuilder();
        int after = 0;
        foreach ((int start, int length, int ticks) in CodeSpans(heading))
        {
            rendered.Append(heading, after, start - after).Append('\u0001').Append(code.Count).Append('\u0001');
            code.Add(heading.Substring(start + ticks, length - 2 * ticks));
            after = start + length;
        }

        rendered.Append(heading, after, heading.Length - after);
        // The patterns look ahead from every bracket and underscore, so their time grows with the square of
        // the length. A longer heading keeps its marks; a link to it is then reported and not missed.
        string text = rendered.ToString();
        if (text.Length <= LongestRendered)
        {
            text = RenderInline(text);
        }

        text = Regex.Replace(WebUtility.HtmlDecode(text), "\u0001(\\d+)\u0001", m => code[int.Parse(m.Groups[1].Value)]);

        var slug = new StringBuilder();
        foreach (Rune rune in text.Trim().ToLowerInvariant().EnumerateRunes())
        {
            if (rune.Value is ' ' or '-')
            {
                slug.Append('-');
            }
            else if (IsWord(rune))
            {
                slug.Append(rune.ToString());
            }
        }

        return slug.ToString();
    }

    private static string RenderInline(string text)
    {
        text = InlineLink.Replace(text, m => m.Value[0] == '!' ? string.Empty : m.Groups["text"].Value);
        text = HtmlTag.Replace(text, string.Empty);
        return Emphasis.Replace(text, "${text}");
    }

    private static bool IsWord(Rune rune) => Rune.GetUnicodeCategory(rune) is
        System.Globalization.UnicodeCategory.UppercaseLetter or System.Globalization.UnicodeCategory.LowercaseLetter
        or System.Globalization.UnicodeCategory.TitlecaseLetter or System.Globalization.UnicodeCategory.ModifierLetter
        or System.Globalization.UnicodeCategory.OtherLetter or System.Globalization.UnicodeCategory.NonSpacingMark
        or System.Globalization.UnicodeCategory.SpacingCombiningMark or System.Globalization.UnicodeCategory.EnclosingMark
        or System.Globalization.UnicodeCategory.DecimalDigitNumber or System.Globalization.UnicodeCategory.LetterNumber
        or System.Globalization.UnicodeCategory.ConnectorPunctuation;
}
