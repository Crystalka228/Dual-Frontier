using System.Text.RegularExpressions;

namespace DualFrontier.Governance;

/// <summary>How many files of the tree a text names.</summary>
public enum PathMatch
{
    None,
    One,
    Several,
}

/// <summary>The files a text names, in ordinal order.</summary>
public sealed record PathResolution(IReadOnlyList<string> Files)
{
    public PathMatch Match => Files.Count switch
    {
        0 => PathMatch.None,
        1 => PathMatch.One,
        _ => PathMatch.Several,
    };
}

/// <summary>
/// The files of a repository and the two questions asked of them: does this path
/// lead somewhere, and which file does this text mean. Paths are relative to the
/// root with forward slashes and compare by case, as they do on the hosted run.
/// A directory exists when it holds a file, because Git keeps no empty directory.
/// </summary>
public sealed class PathIndex
{
    private readonly HashSet<string> _files = new(StringComparer.Ordinal);
    private readonly List<string> _ordered = new();
    private readonly HashSet<string> _directories = new(StringComparer.Ordinal) { string.Empty };
    private readonly Dictionary<string, List<string>> _byName = new(StringComparer.Ordinal);

    public PathIndex(IEnumerable<string> files)
    {
        foreach (string file in files.OrderBy(f => f, StringComparer.Ordinal))
        {
            if (!_files.Add(file))
            {
                continue;
            }

            _ordered.Add(file);
            string name = file[(file.LastIndexOf('/') + 1)..];
            if (!_byName.TryGetValue(name, out List<string>? homes))
            {
                _byName[name] = homes = new List<string>();
            }

            homes.Add(file);
            for (int slash = file.LastIndexOf('/'); slash > 0; slash = file.LastIndexOf('/', slash - 1))
            {
                _directories.Add(file[..slash]);
            }
        }
    }

    /// <summary>
    /// Indexes what stands on disk under <paramref name="root"/>, not what Git tracks,
    /// so that a root which is no repository reads the same way: an uncommitted
    /// file counts here and is absent from the hosted run. Left out are the
    /// directories the corpus walk skips, the directories <c>.gitignore</c> names and
    /// the subtrees the governed scope excludes, so that a build output or a second
    /// checkout inside the root gives no file a namesake.
    /// </summary>
    public static PathIndex Walk(string root)
    {
        IReadOnlyList<Regex> outside = OutsideTheTree(root);
        var files = new List<string>();
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            string directory = pending.Pop();
            files.AddRange(Directory.GetFiles(directory).Select(f => CorpusWalker.ToPosixRelative(root, f)));
            foreach (string sub in Directory.GetDirectories(directory))
            {
                string relative = CorpusWalker.ToPosixRelative(root, sub);
                if (!CorpusWalker.SkipDirs.Contains(Path.GetFileName(sub)) && !outside.Any(rx => rx.IsMatch(relative)))
                {
                    pending.Push(sub);
                }
            }
        }

        return new PathIndex(files);
    }

    // Each pattern matches a directory, as a root-relative path.
    private static IReadOnlyList<Regex> OutsideTheTree(string root)
    {
        var patterns = new List<Regex>(
            ExclusionConfig.Load(RepoPaths.ExclusionsPath(root)).ExcludedPatterns
                .Where(p => p.EndsWith("/**", StringComparison.Ordinal))
                .Select(p => ExclusionConfig.GlobToRegex(p[..^3])));

        string ignore = Path.Combine(root, ".gitignore");
        foreach (string line in File.Exists(ignore) ? File.ReadAllLines(ignore) : Array.Empty<string>())
        {
            string entry = line.Trim();
            if (entry.StartsWith('#') || entry.StartsWith('!') || !entry.EndsWith('/'))
            {
                continue;
            }

            // A slash before the last character ties the entry to the root; without one it names a directory anywhere.
            entry = entry.TrimEnd('/');
            patterns.Add(ExclusionConfig.GlobToRegex(entry.Contains('/') ? entry.TrimStart('/') : "**/" + entry));
            if (!entry.Contains('/'))
            {
                patterns.Add(ExclusionConfig.GlobToRegex(entry));
            }
        }

        return patterns;
    }

    /// <summary>Every file, in ordinal order.</summary>
    public IReadOnlyList<string> Files => _ordered;

    public bool ContainsFile(string path) => _files.Contains(path);

    public bool ContainsDirectory(string path) => _directories.Contains(path);

    /// <summary>The directory that holds a path; the empty text is the root.</summary>
    public static string DirectoryOf(string path) => path[..Math.Max(path.LastIndexOf('/'), 0)];

    /// <summary>
    /// The root-relative form of <paramref name="path"/> written in
    /// <paramref name="fromDirectory"/>; a leading slash starts at the root. Null when
    /// the path climbs out of the root.
    /// </summary>
    public static string? Normalize(string path, string fromDirectory = "")
    {
        var parts = new List<string>();
        string joined = path.StartsWith('/') ? path : fromDirectory + "/" + path;
        foreach (string part in joined.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == "..")
            {
                if (parts.Count == 0)
                {
                    return null;
                }

                parts.RemoveAt(parts.Count - 1);
            }
            else if (part != ".")
            {
                parts.Add(part);
            }
        }

        return string.Join('/', parts);
    }

    /// <summary>
    /// The files a path named in prose means. A path from the root, or from
    /// <paramref name="fromDirectory"/>, names one file; otherwise a file name, or the
    /// tail of a path, names every file that ends with it. No file ends with a text that
    /// begins with <c>/</c>, <c>./</c> or <c>../</c>, so such a text is found where it says or not at all.
    /// </summary>
    public PathResolution Resolve(string text, string fromDirectory = "")
    {
        if (text.Contains('/'))
        {
            string? path = _files.Contains(text) ? text : Normalize(text, fromDirectory);
            if (path is not null && _files.Contains(path))
            {
                return new PathResolution(new[] { path });
            }
        }

        string name = text[(text.LastIndexOf('/') + 1)..];
        return new PathResolution(_byName.TryGetValue(name, out List<string>? homes)
            ? homes.Where(f => f == text || f.EndsWith("/" + text, StringComparison.Ordinal)).ToList()
            : Array.Empty<string>());
    }
}
