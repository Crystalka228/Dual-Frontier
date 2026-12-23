using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace DualFrontier.Governance;

/// <summary>What a project takes from the project it names.</summary>
public enum ReferenceKind
{
    /// <summary>The code compiles against it.</summary>
    Real,

    /// <summary>It is built first, and the code cannot name it.</summary>
    BuildOrder,

    /// <summary>It runs inside the compiler.</summary>
    Analyzer,
}

/// <summary>One project named by another.</summary>
/// <param name="Target">The directory of the project that is named.</param>
/// <param name="Kind">What is taken from it.</param>
/// <param name="When">The build property it waits for, or null.</param>
public sealed record ModuleReference(string Target, ReferenceKind Kind, string? When);

/// <summary>What a project file says, the files MSBuild reads around it included.</summary>
/// <param name="File">The project file.</param>
/// <param name="AssemblyName">The assembly name, or the name of the file.</param>
/// <param name="ModuleKind">The property <c>ModuleKind</c>: what the project is, where its place does not say it.</param>
/// <param name="References">The projects it names.</param>
/// <param name="Friends">Assembly names, as <c>InternalsVisibleTo</c> gives them, each with the build property it waits for.</param>
/// <param name="Packages">The packages it names.</param>
/// <param name="LinkedSources">Source files of other directories that this project compiles.</param>
/// <param name="ReadFiles">The project file and the shared files that apply to it.</param>
/// <param name="Unread">Entries the reader could not follow, so that a gap in the map is said and not passed over.</param>
public sealed record ProjectFacts(
    string File,
    string AssemblyName,
    string? ModuleKind,
    IReadOnlyList<ModuleReference> References,
    IReadOnlyList<string> Friends,
    IReadOnlyList<string> Packages,
    IReadOnlyList<string> LinkedSources,
    IReadOnlyList<string> ReadFiles,
    IReadOnlyList<string> Unread);

/// <summary>
/// Reads project files as text, without MSBuild: properties, items and one
/// comparison in a condition, in the order MSBuild applies the nearest
/// <c>Directory.Build.props</c>, the project and the nearest
/// <c>Directory.Build.targets</c>. Items inside a target exist only while it runs
/// and are left out. A property that no project file sets comes from the command
/// line: an entry that depends on one is kept and says so.
/// </summary>
public sealed class ProjectReader
{
    private static readonly Regex Comparison = new(@"^\s*'\$\((?<name>\w+)\)'\s*(?<op>==|!=)\s*'(?<value>[^'$]*)'\s*$");
    private static readonly Regex ItemList = new(@"^@\((?<name>\w+)\)$");

    private readonly PathIndex _index;
    private readonly SourceText _source;
    private readonly Dictionary<string, XElement?> _documents = new(StringComparer.Ordinal);
    private readonly HashSet<string> _setSomewhere = new(StringComparer.OrdinalIgnoreCase);

    public ProjectReader(PathIndex index, SourceText source)
    {
        _index = index;
        _source = source;
    }

    /// <summary>The facts of every <c>*.csproj</c> of the tree, by the directory that holds it.</summary>
    public IReadOnlyDictionary<string, ProjectFacts> ReadAll()
    {
        var projects = _index.Files.Where(f => f.EndsWith(".csproj", StringComparison.Ordinal))
            .ToDictionary(f => f, Chain, StringComparer.Ordinal);
        foreach (XElement property in projects.Values.SelectMany(chain => chain.Parts)
                     .SelectMany(part => Groups(part.Root, "PropertyGroup")).SelectMany(group => group.Elements()))
        {
            _setSomewhere.Add(property.Name.LocalName);
        }

        return projects.ToDictionary(p => PathIndex.DirectoryOf(p.Key), p => Read(p.Key, p.Value.Parts, p.Value.Unread), StringComparer.Ordinal);
    }

    private sealed record Part(string File, XElement Root);

    private sealed record Item(string Name, string Include, XElement Element, string? When, string File);

    // The files MSBuild reads for a project, in its order, and the imports that lead to no file of the tree.
    private (List<Part> Parts, List<string> Unread) Chain(string project)
    {
        var chain = new List<Part>();
        var unread = new List<string>();
        AddWithImports(Nearest(project, "Directory.Build.props"), chain, unread);
        AddWithImports(project, chain, unread);
        AddWithImports(Nearest(project, "Directory.Build.targets"), chain, unread);
        return (chain, unread);
    }

    private string? Nearest(string project, string name)
    {
        string directory = PathIndex.DirectoryOf(project);
        while (true)
        {
            string candidate = directory.Length == 0 ? name : directory + "/" + name;
            if (_index.ContainsFile(candidate) || directory.Length == 0)
            {
                return _index.ContainsFile(candidate) ? candidate : null;
            }

            directory = PathIndex.DirectoryOf(directory);
        }
    }

    private void AddWithImports(string? file, List<Part> chain, List<string> unread)
    {
        if (file is null || chain.Any(part => part.File == file) || Document(file) is not { } root)
        {
            return;
        }

        // A path is written from the file that imports; an import with an Sdk is one of the SDK.
        foreach (XElement import in root.Elements().Where(e => e.Name.LocalName == "Import" && e.Attribute("Sdk") is null))
        {
            string written = (string?)import.Attribute("Project") ?? string.Empty;
            if (PathIndex.Normalize(Expand(written, file), PathIndex.DirectoryOf(file)) is { } imported && _index.ContainsFile(imported))
            {
                AddWithImports(imported, chain, unread);
            }
            else
            {
                unread.Add($"Import '{written}' of {file} leads to no file of the tree");
            }
        }

        chain.Add(new Part(file, root));
    }

    private XElement? Document(string file)
    {
        if (!_documents.TryGetValue(file, out XElement? root))
        {
            try
            {
                root = XDocument.Parse(_source.Read(file)).Root;
            }
            catch (XmlException)
            {
                root = null;
            }

            _documents[file] = root;
        }

        return root;
    }

    private static IEnumerable<XElement> Groups(XElement root, string name) =>
        root.Elements().Where(e => e.Name.LocalName == name);

    private ProjectFacts Read(string project, List<Part> chain, List<string> unread)
    {
        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (XElement group in chain.SelectMany(part => Groups(part.Root, "PropertyGroup")))
        {
            foreach (XElement property in group.Elements())
            {
                if (Holds(group, properties) is (true, null) && Holds(property, properties) is (true, null))
                {
                    properties[property.Name.LocalName] = property.Value.Trim();
                }
            }
        }

        if (chain.All(part => part.File != project))
        {
            unread.Add("the project file is no XML");
        }

        List<Item> items = Items(chain, properties, project, unread);
        var references = new List<ModuleReference>();
        foreach (Item item in items.Where(i => i.Name == "ProjectReference"))
        {
            string[] targets = Files(item.Include, project);
            if (targets.Length == 0)
            {
                unread.Add($"ProjectReference '{item.Include}' leads to no project of the tree");
            }

            references.AddRange(targets.Select(t => new ModuleReference(PathIndex.DirectoryOf(t), KindOf(item.Element), item.When)));
        }

        string directory = PathIndex.DirectoryOf(project) + "/";
        return new ProjectFacts(
            project,
            properties.GetValueOrDefault("AssemblyName") ?? Path.GetFileNameWithoutExtension(project),
            properties.GetValueOrDefault("ModuleKind"),
            references.Distinct().OrderBy(r => r.Target, StringComparer.Ordinal).ThenBy(r => r.When, StringComparer.Ordinal).ToList(),
            Sorted(items.Where(i => i.Name == "InternalsVisibleTo").Select(i => i.When is null ? i.Include : $"{i.Include} when {i.When}")),
            Sorted(items.Where(i => i.Name == "PackageReference").Select(i => i.Include)),
            Sorted(items.Where(i => i.Name == "Compile").SelectMany(i => Files(i.Include, project))
                .Where(f => !f.StartsWith(directory, StringComparison.Ordinal))),
            chain.Select(part => part.File).ToList(),
            unread);
    }

    private List<Item> Items(
        List<Part> chain, IReadOnlyDictionary<string, string> properties, string project, List<string> unread)
    {
        var items = new List<Item>();
        foreach (Part part in chain)
        {
            foreach (XElement group in Groups(part.Root, "ItemGroup"))
            {
                (bool groupHolds, string? groupWhen) = Holds(group, properties);
                foreach (XElement element in group.Elements())
                {
                    (bool holds, string? when) = Holds(element, properties);
                    if (!groupHolds || !holds || (string?)element.Attribute("Include") is not { } includes)
                    {
                        continue;
                    }

                    when = string.Join(" and ", new[] { groupWhen, when }.OfType<string>());
                    foreach (string include in includes.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        // An item list stands for the entries read so far under its name.
                        IEnumerable<string> entries = ItemList.Match(include) is { Success: true } list
                            ? items.Where(i => i.Name == list.Groups["name"].Value).Select(i => i.Include).ToList()
                            : new[] { Expand(include, part.File, project) };
                        items.AddRange(entries.Select(entry =>
                            new Item(element.Name.LocalName, entry, element, when.Length == 0 ? null : when, part.File)));
                    }
                }
            }
        }

        foreach (Item item in items.Where(i => i.Name is "ProjectReference" or "InternalsVisibleTo" or "Compile"
                     && (i.Include.Contains("$(") || i.Include.Contains("@(") || i.Include.Contains("%("))).ToList())
        {
            unread.Add($"{item.Name} '{item.Include}' of {item.File} depends on what only a build knows");
            items.Remove(item);
        }

        return items;
    }

    // MSBuild resolves a relative path of an item against the project, wherever the item is written.
    private string[] Files(string include, string project)
    {
        string? path = PathIndex.Normalize(include, include.StartsWith('/') ? string.Empty : PathIndex.DirectoryOf(project));
        if (path is null || !path.Contains('*'))
        {
            return path is not null && _index.ContainsFile(path) ? new[] { path } : Array.Empty<string>();
        }

        // `**` between two slashes stands for no directory too.
        Regex[] shapes = { ExclusionConfig.GlobToRegex(path), ExclusionConfig.GlobToRegex(path.Replace("/**/", "/")) };
        return _index.Files.Where(f => shapes.Any(shape => shape.IsMatch(f))).ToArray();
    }

    private static string Expand(string text, string file, string? project = null)
    {
        text = text.Replace("$(MSBuildThisFileDirectory)", "/" + PathIndex.DirectoryOf(file) + "/");
        return (project is null ? text : text.Replace("$(MSBuildProjectDirectory)", "/" + PathIndex.DirectoryOf(project))).Replace('\\', '/');
    }

    private static ReferenceKind KindOf(XElement reference) =>
        Metadata(reference, "OutputItemType") == "Analyzer" ? ReferenceKind.Analyzer
        : string.Equals(Metadata(reference, "ReferenceOutputAssembly"), "false", StringComparison.OrdinalIgnoreCase) ? ReferenceKind.BuildOrder
        : ReferenceKind.Real;

    private static string? Metadata(XElement item, string name) =>
        (string?)item.Attribute(name) ?? item.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim();

    // Whether an element applies, and the command-line property it waits for.
    private (bool Holds, string? When) Holds(XElement element, IReadOnlyDictionary<string, string> properties)
    {
        string condition = ((string?)element.Attribute("Condition") ?? string.Empty).Trim();
        if (condition.Length == 0)
        {
            return (true, null);
        }

        if (Comparison.Match(condition) is not { Success: true } comparison)
        {
            return (true, condition);
        }

        string name = comparison.Groups["name"].Value, value = comparison.Groups["value"].Value, op = comparison.Groups["op"].Value;
        if (!properties.TryGetValue(name, out string? actual) && !_setSomewhere.Contains(name))
        {
            return (true, name + (op == "==" ? "=" : "!=") + value);
        }

        return (string.Equals(actual ?? string.Empty, value, StringComparison.OrdinalIgnoreCase) == (op == "=="), null);
    }

    private static IReadOnlyList<string> Sorted(IEnumerable<string> values) =>
        values.Distinct(StringComparer.Ordinal).OrderBy(v => v, StringComparer.Ordinal).ToList();
}
