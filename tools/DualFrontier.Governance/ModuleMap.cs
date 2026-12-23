using System.Text.Json;
using System.Text.RegularExpressions;

namespace DualFrontier.Governance;

/// <summary>
/// One module: a directory with a project file or a <c>CMakeLists.txt</c>, a
/// directory inside one that has a module document of its own, or any other
/// directory whose module document carries a block.
/// </summary>
/// <param name="Path">The directory, which is also the id.</param>
/// <param name="Name">The assembly name, or the name of the directory.</param>
/// <param name="Kind">
/// engine, game, mod, tool, distribution, test, fixture, or <see cref="ModuleMap.Undeclared"/>.
/// </param>
/// <param name="PartOf">The module around a directory that is no project; the references are found there.</param>
/// <param name="Document">The module document.</param>
/// <param name="Block">What that document says of the module, when it has a block.</param>
/// <param name="CoveredBy">The module whose document speaks for this one.</param>
/// <param name="Project">What the project file says; null for the native kernel and for a directory in a project.</param>
/// <param name="ModId">The id of the mod manifest beside the project.</param>
/// <param name="RootMod">True when the game manifest names that mod.</param>
/// <param name="Exports">Headers that export C entry points.</param>
/// <param name="Imports">Module whose entry points are imported, to the C# files that declare them.</param>
/// <param name="TestedBy">Test projects that name this module, for their code or for the build order.</param>
public sealed record Module(
    string Path,
    string Name,
    string Kind,
    string? PartOf,
    string? Document,
    ModuleBlock? Block,
    string? CoveredBy,
    ProjectFacts? Project,
    string? ModId,
    bool RootMod,
    IReadOnlyList<string> Exports,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Imports,
    IReadOnlyList<string> TestedBy)
{
    public bool IsTestCode => Kind is "test" or "fixture";

    /// <summary>True when the module has to say what it can do.</summary>
    public bool NeedsBlock => !IsTestCode;

    /// <summary>True when a document says what the module can do, its own or that of another module.</summary>
    public bool IsDescribed => Block is not null || CoveredBy is not null;

    /// <summary>True for a project <c>dotnet test</c> runs.</summary>
    public bool RunsByTestCommand => Project?.Packages.Contains("Microsoft.NET.Test.Sdk") == true;

    public IEnumerable<ModuleReference> References => Project?.References ?? Array.Empty<ModuleReference>();
}

/// <summary>The place a version is written: a file and the constants that make it, joined by dots.</summary>
/// <param name="Text">As the block writes it.</param>
/// <param name="File">Null when there is no version, or the place leads to no single file.</param>
/// <param name="Version">Null when there is no version, or the file does not hold every constant.</param>
public sealed record VersionPlace(string Text, string? File, string? Version)
{
    public bool IsNone => Text == ModuleBlock.NoVersion;
}

/// <summary>A copy of a contract that another module keeps.</summary>
public sealed record ContractMirror(string Module, VersionPlace Place);

/// <summary>What two modules have to agree on and the compiler does not check.</summary>
/// <param name="Name">As the block of the provider gives it.</param>
/// <param name="ProvidedBy">The module that decides about it.</param>
/// <param name="Place">Where its version is written.</param>
/// <param name="Headers">The headers whose entry points belong to it.</param>
/// <param name="Mirrors">The copies other modules keep.</param>
/// <param name="UsedBy">The modules that import one of its entry points, or say that they use it.</param>
public sealed record Contract(
    string Name,
    string ProvidedBy,
    VersionPlace Place,
    IReadOnlyList<string> Headers,
    IReadOnlyList<ContractMirror> Mirrors,
    IReadOnlyList<string> UsedBy);

/// <summary>State that exists once in a process.</summary>
public sealed record Resource(string Name, string HeldBy, HeldState Held);

/// <summary>
/// Who depends on whom, derived from the project files, the headers, the import
/// declarations, the game manifest and the blocks of the module documents. It is
/// computed anew for every command; <c>docs/governance/MODULE_MAP.yaml</c> is its
/// written form.
/// </summary>
public sealed class ModuleMap
{
    /// <summary>The kind of a project whose place does not say it and whose file does not either.</summary>
    public const string Undeclared = "undeclared";

    /// <summary>The kinds the project property <c>ModuleKind</c> may name.</summary>
    public static readonly IReadOnlyList<string> Kinds =
        new[] { "distribution", "engine", "fixture", "game", "mod", "test", "tool" };

    private static readonly string[] CodeKinds = { ".cs", ".cpp", ".h" };

    private readonly Dictionary<string, Module> _byPath = new(StringComparer.Ordinal);
    private readonly SourceText _source;

    public PathIndex Index { get; }

    /// <summary>In ordinal order of the path.</summary>
    public IReadOnlyList<Module> Modules { get; }

    public IReadOnlyList<Contract> Contracts { get; }

    public IReadOnlyList<Resource> Resources { get; }

    /// <summary>The exported C entry points, each with its header.</summary>
    public IReadOnlyDictionary<string, string> EntryPoints { get; }

    /// <summary>What stood in the way of the derivation: a block that cannot be read, a document that may not have one.</summary>
    public IReadOnlyList<Finding> Findings { get; }

    private ModuleMap(string root, PathIndex index, IReadOnlyList<Frontmatter> docs)
    {
        Index = index;
        _source = new SourceText(root);
        var findings = new List<Finding>();
        IReadOnlyDictionary<string, ProjectFacts> projects = new ProjectReader(index, _source).ReadAll();
        Dictionary<string, (string Document, ModuleBlock? Block)> documents = ReadDocuments(docs, findings);

        var directories = new HashSet<string>(projects.Keys, StringComparer.Ordinal);
        directories.UnionWith(index.Files.Where(f => f.EndsWith("/CMakeLists.txt", StringComparison.Ordinal)).Select(PathIndex.DirectoryOf));
        var whole = new HashSet<string>(directories, StringComparer.Ordinal);
        directories.UnionWith(documents.Where(d => d.Value.Block is not null || Around(d.Key, whole) is not null).Select(d => d.Key));

        IReadOnlyList<string> rootMods = Json(index, "game.manifest.json") is { } game && game.TryGetProperty("rootMods", out JsonElement ids)
            && ids.ValueKind == JsonValueKind.Array
            ? ids.EnumerateArray().Select(id => id.ToString()).ToList()
            : Array.Empty<string>();
        var coveredBy = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach ((string directory, (_, ModuleBlock? block)) in documents.OrderBy(d => d.Key, StringComparer.Ordinal))
        {
            foreach (string covered in block?.Covers ?? Array.Empty<string>())
            {
                coveredBy.TryAdd(covered, directory);
            }
        }

        var entryPoints = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string header in index.Files.Where(f => f.EndsWith(".h", StringComparison.Ordinal)))
        {
            foreach (string entry in CAbi.Exports(_source.Read(header)))
            {
                entryPoints.TryAdd(entry, header);
            }
        }

        EntryPoints = entryPoints;
        ILookup<string, string> exports = entryPoints.Values.Distinct().ToLookup(h => Around(h, directories) ?? string.Empty);
        ILookup<string, (string File, string Header)> imports = index.Files
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal))
            .SelectMany(f => CAbi.Imports(_source.Read(f)).Where(entryPoints.ContainsKey).Select(e => (File: f, Header: entryPoints[e])))
            .Distinct()
            .ToLookup(i => Around(i.File, directories) ?? string.Empty);
        ILookup<string, string> testedBy = projects
            .Where(p => KindOf(p.Key, p.Value) == "test")
            .SelectMany(p => p.Value.References.Where(r => r.Kind != ReferenceKind.Analyzer).Select(r => (Test: p.Key, r.Target)))
            .Distinct()
            .ToLookup(t => t.Target, t => t.Test);

        foreach (string path in directories.OrderBy(d => d, StringComparer.Ordinal))
        {
            ProjectFacts? project = projects.GetValueOrDefault(path);
            string? partOf = whole.Contains(path) ? null : Around(path, whole);
            string kindSource = partOf ?? path;
            string? modId = Json(index, path + "/mod.manifest.json") is { } manifest && manifest.TryGetProperty("id", out JsonElement id)
                ? id.ToString()
                : null;
            (string? document, ModuleBlock? block) = documents.TryGetValue(path, out (string, ModuleBlock?) described) ? described : (null, null);
            _byPath[path] = new Module(
                path,
                project?.AssemblyName ?? path[(path.LastIndexOf('/') + 1)..],
                KindOf(kindSource, projects.GetValueOrDefault(kindSource)),
                partOf,
                document,
                block,
                coveredBy.GetValueOrDefault(path),
                project,
                modId,
                modId is not null && rootMods.Contains(modId),
                exports[path].OrderBy(h => h, StringComparer.Ordinal).ToList(),
                imports[path].GroupBy(i => Around(i.Header, directories) ?? string.Empty, StringComparer.Ordinal)
                    .OrderBy(g => g.Key, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(i => i.File).Distinct().ToList(), StringComparer.Ordinal),
                testedBy[path].OrderBy(t => t, StringComparer.Ordinal).ToList());
        }

        Modules = _byPath.Values.ToList();
        Contracts = ReadContracts();
        Resources = Modules
            .SelectMany(m => (m.Block?.Holds ?? new Dictionary<string, HeldState>()).Select(h => new Resource(h.Key, m.Path, h.Value)))
            .OrderBy(r => r.Name, StringComparer.Ordinal).ThenBy(r => r.HeldBy, StringComparer.Ordinal)
            .ToList();
        Findings = findings;
    }

    public static ModuleMap Derive(string root, PathIndex index, IReadOnlyList<Frontmatter> docs) => new(root, index, docs);

    /// <summary>The text of a file of the tree.</summary>
    public string Read(string file) => _source.Read(file);

    /// <summary>The module at a directory.</summary>
    public Module? At(string path) => _byPath.GetValueOrDefault(path);

    /// <summary>The innermost module that holds a path, or null.</summary>
    public Module? Of(string path) => Around(path, _byPath.Keys) is { } directory ? _byPath[directory] : null;

    /// <summary>The module whose document speaks for this one: another one, or itself.</summary>
    public Module SpeakerFor(Module module) => module.CoveredBy is { } speaker ? At(speaker) ?? module : module;

    /// <summary>The files of the modules that are no test code, which are the ones a rule can be written twice in.</summary>
    public IEnumerable<string> ProductFiles(IReadOnlyList<string> extensions) =>
        Index.Files.Where(f => extensions.Contains(f[(f.LastIndexOf('.') + 1)..]) && Of(f) is { IsTestCode: false });

    /// <summary>The C#, C++ and header files of every module, tests included.</summary>
    public IEnumerable<string> CodeFiles => Index.Files.Where(f => CodeKinds.Any(k => f.EndsWith(k, StringComparison.Ordinal)));

    /// <summary>The product files where the pattern of an object occurs.</summary>
    public IReadOnlyList<string> Hits(Trace trace) => ProductFiles(trace.In).Where(f => trace.Pattern.IsMatch(Read(f))).ToList();

    private static string? Around(string path, IReadOnlyCollection<string> directories)
    {
        for (string at = path; at.Length > 0; at = PathIndex.DirectoryOf(at))
        {
            if (directories.Contains(at))
            {
                return at;
            }
        }

        return null;
    }

    private static Dictionary<string, (string Document, ModuleBlock? Block)> ReadDocuments(
        IReadOnlyList<Frontmatter> docs, List<Finding> findings)
    {
        var documents = new Dictionary<string, (string Document, ModuleBlock? Block)>(StringComparer.Ordinal);
        foreach (Frontmatter doc in docs.OrderBy(d => d.RelPath, StringComparer.Ordinal))
        {
            void Error(string message) => findings.Add(new Finding(GateCatalog.Module, Severity.Error, doc.RelPath, message));

            foreach (string key in doc.Fields.Keys.Where(k => k != ModuleBlock.Key && Words.Distance(k, ModuleBlock.Key) <= 2))
            {
                Error($"the key '{key}' is one or two letters away from '{ModuleBlock.Key}', and nothing would read it");
            }

            bool isModuleDocument = doc.Category == "F" && doc.Tier == 4
                && doc.RelPath[(doc.RelPath.LastIndexOf('/') + 1)..] is "README.md" or "MODULE.md";
            if (!isModuleDocument)
            {
                if (doc.ContainsKey(ModuleBlock.Key))
                {
                    Error("only a module document has a module block: README.md or MODULE.md, category F, tier 4");
                }

                continue;
            }

            string directory = PathIndex.DirectoryOf(doc.RelPath);
            ModuleBlock? block = doc.ContainsKey(ModuleBlock.Key) ? ModuleBlock.Parse(doc.Raw(ModuleBlock.Key), Error) : null;
            if (documents.TryGetValue(directory, out (string Document, ModuleBlock? Block) other))
            {
                if (block is not null && other.Block is not null)
                {
                    Error($"{other.Document} has a module block for the same directory");
                }

                if (block is null || other.Block is not null)
                {
                    continue;
                }
            }

            documents[directory] = (doc.RelPath, block);
        }

        return documents;
    }

    private static string KindOf(string path, ProjectFacts? project) =>
        project?.ModuleKind ?? path.Split('/')[0] switch
        {
            "mods" => "mod",
            "tools" => "tool",
            "distribution" => "distribution",
            "native" => "engine",
            "tests" => path.StartsWith("tests/Fixture.", StringComparison.Ordinal) ? "fixture" : "test",
            _ => Undeclared,
        };

    private JsonElement? Json(PathIndex index, string path)
    {
        if (!index.ContainsFile(path))
        {
            return null;
        }

        try
        {
            var options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
            JsonElement root = JsonDocument.Parse(_source.Read(path), options).RootElement;
            return root.ValueKind == JsonValueKind.Object ? root : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private IReadOnlyList<Contract> ReadContracts()
    {
        var provided = Modules.SelectMany(m => (m.Block?.Provides ?? Empty).Select(p => (Name: p.Key, Module: m, Place: PlaceOf(p.Value, m)))).ToList();
        return provided.Select(p =>
        {
            // The version of the library is about each of its entry points, so every header belongs to that contract,
            // also one that states a contract of its own.
            bool isWholeLibrary = p.Place.File is { } file && EntryPoints.GetValueOrDefault(CAbi.VersionEntryPoint) == file;
            var headers = p.Module.Exports.Where(h => h == p.Place.File || isWholeLibrary).ToList();
            var importers = Modules.Where(m => m.Imports.Values.SelectMany(f => f).SelectMany(f => CAbi.Imports(Read(f)))
                .Any(e => EntryPoints.TryGetValue(e, out string? header) && headers.Contains(header)));
            return new Contract(
                p.Name,
                p.Module.Path,
                p.Place,
                headers,
                Modules.Where(m => m.Block?.Mirrors.ContainsKey(p.Name) == true)
                    .Select(m => new ContractMirror(m.Path, PlaceOf(m.Block!.Mirrors[p.Name], m))).ToList(),
                importers.Concat(Modules.Where(m => m.Block?.Uses.ContainsKey(p.Name) == true))
                    .Select(m => m.Path).Distinct().OrderBy(m => m, StringComparer.Ordinal).ToList());
        }).OrderBy(c => c.Name, StringComparer.Ordinal).ThenBy(c => c.ProvidedBy, StringComparer.Ordinal).ToList();
    }

    private static readonly IReadOnlyDictionary<string, string> Empty = new Dictionary<string, string>();

    // "File.cs Major Minor": a file, from the module's directory or by a name that fits one file, and its constants.
    private VersionPlace PlaceOf(string text, Module module)
    {
        string[] parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        PathResolution named = Index.Resolve("./" + parts[0], module.Path) is { Match: PathMatch.One } near ? near : Index.Resolve(parts[0]);
        if (text == ModuleBlock.NoVersion || named.Match != PathMatch.One)
        {
            return new VersionPlace(text, null, null);
        }

        List<string?> numbers = parts.Skip(1).Select(constant => ValueOf(constant, Read(named.Files[0]))).ToList();
        bool known = numbers.Count > 0 && numbers.All(n => n is not null);
        return new VersionPlace(text, named.Files[0], known ? string.Join('.', numbers) : null);
    }

    // `#define NAME 1u`, `NAME = 1`, `NAME = "1"` and `NAME = new(2, 2, 0)`, which reads as 2.2.0. What stands in a
    // comment is no value: an old number is often told there.
    private static string? ValueOf(string constant, string code)
    {
        string name = Regex.Escape(constant);
        Match match = Regex.Match(code,
            $@"^(?![ \t]*(?:/\*|\*))(?:(?!//).)*?(?:\#[ \t]*define[ \t]+{name}\b[ \t]+|\b{name}\b\s*=\s*)" +
            @"(?:""(?<value>[^""\n]+)""|(?<value>\d[\d.]*)|new\s*\w*\s*\((?<value>[\d,\s]+)\))",
            RegexOptions.Multiline);
        return match.Success ? Regex.Replace(match.Groups["value"].Value, @"\s*,\s*", ".").Trim() : null;
    }
}
