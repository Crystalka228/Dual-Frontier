using System.Text.RegularExpressions;

namespace DualFrontier.Governance;

/// <summary>
/// G-LINK -- what a document in force says about where things are holds in the tree
/// (FRAMEWORK 14.5). Three checks: a relative link leads to a file or a directory;
/// a <c>#section</c> fragment names a heading of the Markdown document it leads to;
/// a line anchor (<c>File.ext:12</c>, <c>:12-34</c>, <c>:12,34</c>) names lines of a
/// file. A document whose lifecycle is terminal, or that stands in a
/// <c>historical/</c> directory, records what was so then and is not read;
/// <see cref="MarkdownProse"/> says which parts of the others are.
///
/// A finding is a Report. It is a Monitor in <see cref="ClosedRowsPath"/>, and for
/// an anchor whose file name several files bear: the gate cannot tell which is meant.
/// </summary>
public static class LinkGate
{
    /// <summary>The closed rows of the findings ledger keep their words, so what they name is watched, not required.</summary>
    public const string ClosedRowsPath = "docs/LEDGER_ARCHIVE.md";

    // Longer than any path. A link that is never closed would otherwise be read to the end of its line, and
    // a line of such links as often as it has links.
    private const int LongestDestination = 4096;

    private const string Numbers = @"(?<lines>\d+(?:[-\u2013]\d+)?(?:,\d+(?:[-\u2013]\d+)?)*)(?![\p{L}\p{N}_])";

    private static readonly Regex LineAnchor = new(
        @"(?<![\p{L}\p{N}_.\-/])(?<name>[\p{L}\p{N}_.\-/]*\.(?:cs|cpp|h|md|yaml|yml|csproj|props|targets|json|txt|sh))(?:`{1,2}|\*{1,2}|_)?:"
        + Numbers);

    // Cheap to search for, and part of every anchor: a block without it is not scanned.
    private static readonly Regex AnchorTail = new(@"\.(?:cs|cpp|h|md|yaml|yml|csproj|props|targets|json|txt|sh)[`*_]{0,2}:\d");

    private static readonly Regex AnchorAfterLink = new(@"\G:" + Numbers);
    private static readonly Regex Definition = new(@"^ {0,3}\[[^\]^]+\]:[ \t]+(?<dest><[^>\n]*>|\S+)", RegexOptions.Multiline);

    // A scheme with a dot in it would also be the name of a file with a line behind it.
    private static readonly Regex Outside = new(@"^(?:[A-Za-z][A-Za-z0-9+-]+:|//)");

    /// <summary>A link destination, where it stands in its block, and where the link ends.</summary>
    private readonly record struct Link(string Destination, int Start, int End);

    /// <summary>Runs the gate over the enrolled documents of a root that are in force.</summary>
    public static IReadOnlyList<Finding> Validate(string repoRoot, IReadOnlyList<Frontmatter> docs)
    {
        var tree = new Tree(repoRoot);
        var findings = new List<Finding>();
        foreach (Frontmatter doc in docs.Where(IsInForce))
        {
            try
            {
                Check(doc.RelPath, tree, findings);
            }
            catch (RegexMatchTimeoutException ex)
            {
                throw new TimeoutException(
                    $"{doc.RelPath}, or a document it links to, holds text the link check cannot read in time: " +
                    $"the pattern {ex.Pattern} met a line that begins '{ex.Input[..Math.Min(80, ex.Input.Length)]}'", ex);
            }
        }

        return findings;
    }

    private static bool IsInForce(Frontmatter doc) =>
        !(doc.Lifecycle is { } lifecycle && Validators.TerminalLifecycles.Contains(lifecycle))
        && !doc.RelPath.Split('/').SkipLast(1).Contains("historical");

    private static void Check(string path, Tree tree, List<Finding> findings)
    {
        Severity broken = path == ClosedRowsPath ? Severity.Monitor : Severity.Report;
        string directory = path[..Math.Max(path.LastIndexOf('/'), 0)];
        foreach (ProseBlock block in tree.Prose(path).Blocks)
        {
            void Add(int offset, Severity severity, string message) =>
                findings.Add(new Finding(GateCatalog.Link, severity, $"{path}:{block.LineAt(offset)}", message));

            void CheckAnchor(int offset, string anchor, string name, string lines, PathResolution named)
            {
                if (named.Match == PathMatch.None)
                {
                    Add(offset, broken, $"line anchor '{anchor}': '{name}' is no file of the tree");
                }
                else if (named.Match == PathMatch.Several)
                {
                    Add(offset, Severity.Monitor,
                        $"line anchor '{anchor}': '{name}' fits {named.Files.Count} files, so the lines are not checked ({string.Join(", ", named.Files.Take(3))})");
                }
                else
                {
                    int count = tree.LineCount(named.Files[0]);
                    if (Regex.Matches(lines, @"\d+").Any(n => !int.TryParse(n.Value, out int line) || line < 1 || line > count))
                    {
                        Add(offset, broken, $"line anchor '{anchor}': {named.Files[0]} has {count} lines");
                    }
                }
            }

            // A destination is judged as a link; it is blanked so that the anchor scan does not judge it again.
            char[] prose = block.Text.ToCharArray();
            foreach (Link link in Links(block.Text))
            {
                string? target = CheckLink(link, path, directory, tree, broken, Add);
                prose.AsSpan(link.Start, link.Destination.Length).Fill(' ');
                if (target is not null && AnchorAfterLink.Match(block.Text, link.End) is { Success: true } trailing
                    && tree.Index.ContainsFile(target))
                {
                    CheckAnchor(link.Start, $"{link.Destination}{trailing.Value}", link.Destination,
                        trailing.Groups["lines"].Value, new PathResolution(new[] { target }));
                }
            }

            string scanned = new(prose);
            if (!AnchorTail.IsMatch(scanned))
            {
                continue;
            }

            foreach (Match match in LineAnchor.Matches(scanned))
            {
                string name = match.Groups["name"].Value;
                if (name.StartsWith("//", StringComparison.Ordinal) || IsPatternTail(scanned, match.Index, name))
                {
                    continue;
                }

                CheckAnchor(match.Index, match.Value, name, match.Groups["lines"].Value, tree.Index.Resolve(name, directory));
            }
        }
    }

    // `*.cs:12`, `<Name>.cs:12` and `{x}.cs:12` speak of a shape of name; `**File.cs:12**` is bold text.
    private static bool IsPatternTail(string text, int at, string name)
    {
        char before = at > 0 ? text[at - 1] : ' ';
        return before is '>' or '}'
            || (before == '*' && (name[0] is '.' or '/' || at < 2 || text[at - 2] != '*'));
    }

    // Returns the file or directory the link leads to; null when it leads outside or nowhere.
    private static string? CheckLink(
        Link link, string path, string directory, Tree tree, Severity broken, Action<int, Severity, string> add)
    {
        string destination = link.Destination;
        if (destination.Length == 0 || Outside.IsMatch(destination))
        {
            return null;
        }

        int hash = destination.IndexOf('#');
        string address = hash < 0 ? destination : destination[..hash];
        string fragment = hash < 0 ? string.Empty : Uri.UnescapeDataString(destination[(hash + 1)..]);
        address = Uri.UnescapeDataString(address.Split('?')[0]);
        string? target = address.Length == 0 ? path : PathIndex.Normalize(address, directory);
        if (target is null || !(tree.Index.ContainsFile(target) || tree.Index.ContainsDirectory(target)))
        {
            add(link.Start, broken, $"link '{destination}' leads to no file or directory of the tree");
            return null;
        }

        if (fragment.Length > 0 && target.EndsWith(".md", StringComparison.Ordinal) && tree.Index.ContainsFile(target)
            && !tree.Prose(target).Anchors.Contains(fragment))
        {
            add(link.Start, broken, $"link '{destination}': no heading of {target} gives '#{fragment}'");
        }

        return target;
    }

    // Inline links and images, and a reference definition. Code spans hold no links.
    private static IEnumerable<Link> Links(string block)
    {
        if (!block.Contains("](", StringComparison.Ordinal) && !block.Contains("]:", StringComparison.Ordinal))
        {
            yield break;
        }

        string text = MarkdownProse.MaskCode(block);
        foreach (Match definition in Definition.Matches(text))
        {
            Group dest = definition.Groups["dest"];
            int skip = dest.Value.StartsWith('<') ? 1 : 0;
            yield return new Link(block.Substring(dest.Index + skip, dest.Length - 2 * skip), dest.Index + skip, dest.Index + dest.Length);
        }

        int open = text.IndexOf('[');
        for (int at = open < 0 ? -1 : text.IndexOf("](", open, StringComparison.Ordinal);
             at >= 0;
             at = text.IndexOf("](", at + 2, StringComparison.Ordinal))
        {
            int start = SkipSpace(text, at + 2);
            int end, next;
            if (start < text.Length && text[start] == '<')
            {
                start++;
                end = text.IndexOf('>', start, Math.Min(LongestDestination, text.Length - start));
                next = end + 1;
            }
            else
            {
                int depth = 0;
                int last = Math.Min(text.Length, start + LongestDestination);
                for (end = start; end < last && !char.IsWhiteSpace(text[end]); end++)
                {
                    depth += text[end] == '(' ? 1 : text[end] == ')' ? -1 : 0;
                    if (depth < 0)
                    {
                        break;
                    }
                }

                next = end;
            }

            if (end < 0)
            {
                continue;
            }

            next = SkipSpace(text, next);
            if (next < text.Length && text[next] is '"' or '\'' or '(')
            {
                int quote = text.IndexOf(text[next] == '(' ? ')' : text[next], next + 1);
                next = quote < 0 ? text.Length : SkipSpace(text, quote + 1);
            }

            if (next < text.Length && text[next] == ')')
            {
                yield return new Link(block[start..end], start, next + 1);
            }
        }

        static int SkipSpace(string text, int at)
        {
            while (at < text.Length && char.IsWhiteSpace(text[at]))
            {
                at++;
            }

            return at;
        }
    }

    /// <summary>The files of one run, each read once.</summary>
    private sealed class Tree
    {
        private readonly string _root;
        private readonly Dictionary<string, MarkdownProse> _prose = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _lineCounts = new(StringComparer.Ordinal);

        public Tree(string root)
        {
            _root = root;
            Index = PathIndex.Walk(root);
        }

        public PathIndex Index { get; }

        public MarkdownProse Prose(string path)
        {
            if (!_prose.TryGetValue(path, out MarkdownProse? prose))
            {
                _prose[path] = prose = MarkdownProse.Read(File.ReadAllText(Absolute(path)), FrontmatterExtractor.IsReadmeClass(path));
            }

            return prose;
        }

        public int LineCount(string path)
        {
            if (!_lineCounts.TryGetValue(path, out int count))
            {
                _lineCounts[path] = count = File.ReadLines(Absolute(path)).Count();
            }

            return count;
        }

        private string Absolute(string path) => Path.Combine(_root, path.Replace('/', Path.DirectorySeparatorChar));
    }
}
