using System.Text.RegularExpressions;

namespace DualFrontier.Governance;

/// <summary>
/// The questions one can put to the module map. Every answer names what was
/// searched and what the map cannot know, because a map that says "nobody" for
/// "I did not look" makes a reader write the thing a second time.
/// </summary>
public sealed partial class MapQueries
{
    public const string Usage =
        "map who-does <word>...             who can do a thing: each word begins a word of what is said about it, in any order\n" +
        "map who-uses <contract or module>  who depends on it; also a C entry point of the kernel\n" +
        "map if-changed <path>...           what a change of these files can touch, and which tests look at it\n" +
        "map references [module]            which project references which";

    private readonly ModuleMap _map;
    private readonly CapabilityVocabulary _vocabulary;

    public MapQueries(ModuleMap map, CapabilityVocabulary vocabulary)
    {
        _map = map;
        _vocabulary = vocabulary;
    }

    public MapAnswer Ask(IReadOnlyList<string> words)
    {
        string question = words.Count > 0 ? words[0] : string.Empty;
        string[] rest = words.Skip(1).ToArray();
        if (words.FirstOrDefault(w => w.StartsWith("--", StringComparison.Ordinal)) is { } option)
        {
            return WrongUse($"{option} is no option of map", new[] { "--json", "--repo <path>" });
        }

        return (question, rest.Length) switch
        {
            ("who-does", > 0) => WhoDoes(string.Join(' ', rest)),
            ("who-uses", 1) => WhoUses(rest[0]),
            ("if-changed", > 0) => IfChanged(rest),
            ("references", <= 1) => References(rest.FirstOrDefault()),
            _ => WrongUse(question.Length == 0 ? "no question" : $"'{string.Join(' ', words)}' is no question", Usage.Split('\n')),
        };
    }

    // --- who-uses ---

    public MapAnswer WhoUses(string name)
    {
        if (_map.Contracts.FirstOrDefault(c => c.Name == name.ToLowerInvariant()) is { } contract)
        {
            return UsersOf(contract);
        }

        if (_map.EntryPoints.TryGetValue(name, out string? header))
        {
            return UsersOf(name, header);
        }

        IReadOnlyList<Module> modules = ModulesNamed(name);
        if (modules.Count == 1)
        {
            return UsersOf(modules[0]);
        }

        if (modules.Count > 1)
        {
            return WrongUse($"'{name}' fits several modules", modules.Select(m => m.Path));
        }

        return new MapAnswer(1, new Dictionary<string, object?>
        {
            ["question"] = $"who uses '{name}'",
            ["answer"] = "the map knows no contract, module or C entry point of that name",
            ["nearest_known"] = Words.Nearest(name, _map.Contracts.Select(c => c.Name).Concat(_map.Modules.Select(m => m.Name))
                .Concat(name.Contains('_') ? _map.EntryPoints.Keys : Array.Empty<string>()), 5),
            ["searched"] = new[] { "contracts of the module blocks, every module of the tree, the C entry points of the headers" },
            ["not_known"] = NotKnown(),
            [MapAnswer.SilentModules] = Silent(),
        });
    }

    private MapAnswer UsersOf(Contract contract)
    {
        string[] users = PartiesOf(contract).Where(m => m != contract.ProvidedBy).ToArray();
        var entries = contract.Headers.ToHashSet();
        return new MapAnswer(users.Length == 0 ? 1 : 0, new Dictionary<string, object?>
        {
            ["question"] = $"who uses the contract {contract.Name}",
            ["answer"] = users.Length == 0 ? "the map found no user: no module says that it is one, and no import declaration shows one" : string.Join(", ", users),
            ["contract"] = ModuleMapFile.Entry(contract),
            ["declared_use"] = _map.Modules.Where(m => m.Block?.Uses.ContainsKey(contract.Name) == true)
                .Select(m => $"{m.Path} -- {m.Block!.Uses[contract.Name]}").ToList(),
            ["compiles_sources_of_the_provider"] = _map.Modules
                .Where(m => m.Project?.LinkedSources.Any(f => _map.Of(f)?.Path == contract.ProvidedBy) == true).Select(m => m.Path).ToList(),
            ["may_use_it_through_a_mirror"] = _map.Modules.Where(m => !m.IsTestCode && !users.Contains(m.Path)
                && m.References.Any(r => r.Kind == ReferenceKind.Real && contract.Mirrors.Any(mirror => mirror.Module == r.Target)))
                .Select(m => m.Path).ToList(),
            ["entry_points_named_in"] = entries.Count == 0
                ? null
                : NamedIn(new Regex(@"\b[A-Za-z_]\w*\b"), t => _map.EntryPoints.TryGetValue(t, out string? h) && entries.Contains(h)),
            ["tests"] = TestsOf(users.Append(contract.ProvidedBy)),
            ["searched"] = new[]
            {
                "mirrors and uses of the module blocks" + (entries.Count == 0
                    ? string.Empty
                    : ", import declarations of the C# files, and every C# file that names an entry point, in a call or in a comment"),
            },
            ["not_known"] = NotKnown("a module that keeps to a contract without a declaration and without saying so"),
            [MapAnswer.SilentModules] = Silent(),
        });
    }

    private MapAnswer UsersOf(string entryPoint, string header)
    {
        Module provider = _map.Of(header)!;
        List<string> importers = _map.CodeFiles.Where(f => f.EndsWith(".cs", StringComparison.Ordinal) && CAbi.Imports(_map.Read(f)).Contains(entryPoint)).ToList();
        string[] modules = importers.Select(f => _map.Of(f)!.Path).Distinct().ToArray();
        return new MapAnswer(importers.Count == 0 ? 1 : 0, new Dictionary<string, object?>
        {
            ["question"] = $"who uses the entry point {entryPoint}",
            ["answer"] = importers.Count == 0 ? "no C# file imports it" : $"imported in {string.Join(", ", importers)}",
            ["exported_in"] = header,
            ["contracts"] = _map.Contracts.Where(c => c.Headers.Contains(header)).Select(c => c.Name).ToList(),
            ["named_in"] = NamedIn(new Regex($@"\b{Regex.Escape(entryPoint)}\b"), _ => true, provider),
            ["tests"] = TestsOf(modules.Append(provider.Path)),
            ["searched"] = new[] { "every C#, C++ and header file of a module; a name in a comment counts too" },
            ["not_known"] = new[] { "who calls the C# method around it: that needs a compiler" },
        });
    }

    private MapAnswer UsersOf(Module module)
    {
        List<string> Users(ReferenceKind kind, bool testCode) => _map.Modules.Where(m => m.IsTestCode == testCode)
            .SelectMany(m => m.References.Where(r => r.Target == module.Path && r.Kind == kind)
                .Select(r => r.When is null ? m.Path : $"{m.Path} when {r.When}")).ToList();
        string[] direct = _map.Modules.Where(m => m.References.Any(r => r.Target == module.Path && r.Kind == ReferenceKind.Real)).Select(m => m.Path).ToArray();
        string[] importers = _map.Modules.Where(m => m.Imports.ContainsKey(module.Path)).Select(m => m.Path).ToArray();
        List<string> users = Users(ReferenceKind.Real, false), testUsers = Users(ReferenceKind.Real, true);
        var contracts = _map.Contracts.Where(c => c.ProvidedBy == module.Path).ToList();
        string[] parties = contracts.SelectMany(PartiesOf).Distinct().Where(m => m != module.Path).ToArray();
        var kinds = new List<string>();
        void Add(int count, string words)
        {
            if (count > 0)
            {
                kinds.Add($"{count} {words}");
            }
        }

        Add(users.Count, "product projects reference it");
        Add(testUsers.Count, "test projects or fixtures reference it");
        Add(importers.Length, "projects import its C entry points");
        Add(parties.Length, "projects are parties to its contracts");
        if (module.RootMod)
        {
            kinds.Add("the game loads it as a root mod");
        }

        return new MapAnswer(kinds.Count == 0 && module.PartOf is null ? 1 : 0, new Dictionary<string, object?>
        {
            ["question"] = $"who uses the module {module.Path}",
            ["answer"] = module.PartOf is { } around
                ? $"it is a part of {around}; ask for that one to see who references it"
                : kinds.Count == 0 ? "the map found no project that references it" : string.Join("; ", kinds),
            ["referenced_by"] = users,
            ["referenced_by_test_code"] = testUsers,
            ["reached_through_them_by"] = Through(direct),
            ["built_before"] = Users(ReferenceKind.BuildOrder, false).Concat(Users(ReferenceKind.BuildOrder, true)).ToList(),
            ["analyzes"] = Users(ReferenceKind.Analyzer, false),
            ["imports_its_c_abi"] = importers,
            ["sees_its_internals"] = module.Project?.Friends,
            ["compiles_its_sources"] = _map.Modules.Where(m => m.Project?.LinkedSources.Any(f => _map.Of(f) == module) == true).Select(m => m.Path).ToList(),
            ["provides"] = contracts.Select(c => $"{c.Name}: {string.Join(", ", PartiesOf(c).Where(m => m != module.Path).DefaultIfEmpty("no user known"))}").ToList(),
            ["declared_use"] = _map.Modules.Where(m => m.Block?.Uses.ContainsKey(module.Path) == true)
                .Select(m => $"{m.Path} -- {m.Block!.Uses[module.Path]}").ToList(),
            ["tests"] = TestsOf(new[] { module.Path }),
            ["searched"] = new[] { "project files with the shared files around them, import declarations, game.manifest.json, mirrors and uses of the module blocks" },
            ["not_known"] = NotKnown("which types are used, and an assembly that is loaded or a program that is started at run time"),
            [MapAnswer.SilentModules] = Silent(),
        });
    }

    // The projects that reach a module only through another one; the compiler lets them name its types too.
    private IReadOnlyList<string> Through(IReadOnlyList<string> direct)
    {
        var reached = new HashSet<string>(direct, StringComparer.Ordinal);
        int before;
        do
        {
            before = reached.Count;
            reached.UnionWith(_map.Modules.Where(m => m.References.Any(r => r.Kind == ReferenceKind.Real && reached.Contains(r.Target))).Select(m => m.Path));
        }
        while (reached.Count > before);
        return reached.Except(direct).OrderBy(m => m, StringComparer.Ordinal).ToList();
    }

    private static IEnumerable<string> PartiesOf(Contract contract) =>
        contract.Mirrors.Select(m => m.Module).Concat(contract.UsedBy).Append(contract.ProvidedBy)
            .Distinct().OrderBy(m => m, StringComparer.Ordinal);

    // Product files by name; of test code only the project, because there the reader needs what to run.
    private Dictionary<string, object?> NamedIn(Regex token, Func<string, bool> wanted, Module? except = null)
    {
        var product = new List<string>();
        var tests = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string file in _map.CodeFiles.Where(f => except is not null || f.EndsWith(".cs", StringComparison.Ordinal)))
        {
            if (_map.Of(file) is { } module && token.Matches(_map.Read(file)).Any(m => wanted(m.Value)))
            {
                if (module.IsTestCode)
                {
                    tests.Add(module.Path);
                }
                else
                {
                    product.Add(file);
                }
            }
        }

        return new Dictionary<string, object?> { ["product"] = product, ["test_projects"] = tests.ToList() };
    }

    // --- references ---

    public MapAnswer References(string? name)
    {
        IReadOnlyList<Module> modules = name is null ? _map.Modules.Where(m => m.Project is not null && !m.IsTestCode).ToList() : ModulesNamed(name);
        var searched = new[] { "*.csproj with the Directory.Build files around them" };
        if (name is not null && modules.Count != 1)
        {
            return modules.Count > 1
                ? WrongUse($"'{name}' fits several modules", modules.Select(m => m.Path))
                : new MapAnswer(1, new Dictionary<string, object?>
                {
                    ["question"] = $"what '{name}' references",
                    ["answer"] = "the map knows no module of that name",
                    ["nearest_known"] = Words.Nearest(name, _map.Modules.Select(m => m.Name), 5),
                    ["searched"] = searched,
                });
        }

        return name is null ? AllReferences(modules, searched) : new MapAnswer(0, new Dictionary<string, object?>
        {
            ["question"] = $"what {modules[0].Path} references",
            ["answer"] = string.Join(", ", ReferencesOf(modules[0], ReferenceKind.Real)
                .DefaultIfEmpty(modules[0].PartOf is { } around ? $"what {around} references" : "no project")),
            ["module"] = ModuleMapFile.Entry(modules[0]),
            ["searched"] = searched,
            ["not_known"] = new[] { "what a mod loads at run time by its manifest" },
        });
    }

    // One line for each project; what most of them share is said once, from the other end.
    private static MapAnswer AllReferences(IReadOnlyList<Module> modules, string[] searched)
    {
        var names = modules.ToDictionary(m => m.Path, m => ShortName(m.Path), StringComparer.Ordinal);
        var assemblies = modules.ToDictionary(m => m.Name, m => ShortName(m.Path), StringComparer.Ordinal);
        List<string> FromTheOtherEnd(ReferenceKind kind) => modules
            .SelectMany(m => m.References.Where(r => r.Kind == kind).Select(r => (r.Target, m.Path)))
            .GroupBy(e => e.Target, e => names[e.Path], StringComparer.Ordinal)
            .Select(g => $"{ShortName(g.Key)}: {string.Join(", ", g)}").ToList();
        return new MapAnswer(0, new Dictionary<string, object?>
        {
            ["question"] = "which project references which",
            ["answer"] = "one line for each project outside tests/, without the beginning DualFrontier. of the names",
            ["references"] = modules.GroupBy(m => m.Path.Split('/')[0], StringComparer.Ordinal).ToDictionary(g => g.Key, object? (g) => g
                .Select(m => $"{names[m.Path]} ({m.Kind}): {string.Join(", ", ReferencesOf(m, ReferenceKind.Real).DefaultIfEmpty("no project"))}").ToList()),
            ["shows_internals_to"] = modules
                .Select(m => (m.Path, To: m.Project!.Friends.Select(f => f.Split(" when ")).Where(f => assemblies.ContainsKey(f[0]))
                    .Select(f => string.Join(" when ", f.Skip(1).Prepend(assemblies[f[0]]))).ToList()))
                .Where(m => m.To.Count > 0).Select(m => $"{names[m.Path]}: {string.Join(", ", m.To)}").ToList(),
            ["is_built_before"] = FromTheOtherEnd(ReferenceKind.BuildOrder),
            ["analyzes"] = FromTheOtherEnd(ReferenceKind.Analyzer),
            ["searched"] = searched,
            ["not_known"] = new[] { "what a mod loads at run time by its manifest; test projects and fixtures are left out, ask for one by its name" },
        });
    }

    private static string ShortName(string path)
    {
        string name = path[(path.LastIndexOf('/') + 1)..];
        return name.StartsWith("DualFrontier.", StringComparison.Ordinal) ? name["DualFrontier.".Length..] : name;
    }

    private static IEnumerable<string> ReferencesOf(Module module, ReferenceKind kind) =>
        module.References.Where(r => r.Kind == kind)
            .Select(r => ShortName(r.Target) + (r.When is null ? string.Empty : $" when {r.When}"));

    // --- shared ---

    // The test projects that name a module, or the project around it, or are the module.
    private IEnumerable<string> TestProjectsOf(string path)
    {
        Module module = _map.At(path)!;
        return module.Kind == "test" ? new[] { path } : module.PartOf is { } around ? _map.At(around)!.TestedBy : module.TestedBy;
    }

    // The test projects that can name a type of one of the modules, though they reference another project only.
    private IEnumerable<string> ReachedTests(IEnumerable<string> modules)
    {
        string[] from = modules.Select(m => _map.At(m)!).Where(m => !m.IsTestCode).Select(m => m.PartOf ?? m.Path).Distinct().ToArray();
        return Through(from).Where(m => _map.At(m)!.Kind == "test").Except(from.SelectMany(TestProjectsOf));
    }

    private Dictionary<string, object?>? TestsOf(IEnumerable<string> modules)
    {
        string[] about = modules.ToArray();
        List<Module> projects = about.SelectMany(TestProjectsOf).Distinct().OrderBy(t => t, StringComparer.Ordinal).Select(t => _map.At(t)!).ToList();
        List<string> reached = ReachedTests(about).Except(projects.Select(p => p.Path)).Where(t => _map.At(t)!.RunsByTestCommand).ToList();
        return projects.Count + reached.Count == 0 ? null : new Dictionary<string, object?>
        {
            ["name_it"] = projects.Where(p => p.RunsByTestCommand).Select(p => p.Path).ToList(),
            ["reach_it_through_other_projects"] = reached,
            ["started_by_hand"] = projects.Where(p => !p.RunsByTestCommand).Select(p => p.Path).ToList(),
        };
    }

    // By path, by assembly name, or by the end of either; the most exact form that fits anything decides.
    private IReadOnlyList<Module> ModulesNamed(string name)
    {
        string text = name.Replace('\\', '/').Trim('/');
        Func<Module, bool>[] forms =
        {
            m => m.Path == text,
            m => string.Equals(m.Name, text, StringComparison.OrdinalIgnoreCase) || m.ModId == text,
            m => m.Path.EndsWith("/" + text, StringComparison.OrdinalIgnoreCase),
            m => m.Path.EndsWith("/DualFrontier." + text, StringComparison.OrdinalIgnoreCase),
            m => m.Path.EndsWith("." + text, StringComparison.OrdinalIgnoreCase),
        };
        return forms.Select(form => _map.Modules.Where(form).ToList()).FirstOrDefault(found => found.Count > 0) ?? new List<Module>();
    }

    private string[] Silent() => _map.Modules.Where(m => m.NeedsBlock && !m.IsDescribed).Select(m => m.Path).ToArray();

    // The modules themselves go under a field of their own that only the JSON prints: the list is long and the same every time.
    private List<string> NotKnown(params string[] more)
    {
        int silent = Silent().Length;
        return silent == 0 ? more.ToList() : more.Append(
            $"what {silent} modules can do, use or hold: they have no block yet and stand in without_block of {ModuleGate.VocabularyPath}").ToList();
    }

    private static MapAnswer WrongUse(string problem, IEnumerable<string> known) =>
        new(2, new Dictionary<string, object?> { ["wrong_use"] = problem, ["choose"] = known.ToList() });
}
