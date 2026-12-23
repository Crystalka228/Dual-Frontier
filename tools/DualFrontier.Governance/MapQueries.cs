using System.Text.RegularExpressions;

namespace DualFrontier.Governance;

/// <summary>
/// The questions one can put to the module map. Every answer names what was
/// searched and what the map cannot know, because a map that says "nobody" for
/// "I did not look" makes a reader write the thing a second time.
/// </summary>
public sealed class MapQueries
{
    public const string Usage =
        "map who-does <word>...             who can do a thing: a capability, an object, another name of it, or a part of one\n" +
        "map who-uses <contract or module>  who depends on it; also a C entry point of the kernel\n" +
        "map if-changed <path>...           what a change of these files can touch, and which tests look at it\n" +
        "map references [module]            which project references which";

    private const int ShownFiles = 12;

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

    // --- who-does ---

    public MapAnswer WhoDoes(string word)
    {
        string wanted = Plain(word);
        if (wanted.Length == 0)
        {
            return WrongUse($"'{word}' holds no letter to look for", Usage.Split('\n'));
        }

        string[] capabilities = Claims().Select(c => c.Capability).Concat(Repeats().Select(r => r.Capability))
            .Distinct().OrderBy(c => c, StringComparer.Ordinal).ToArray();
        string[] found = capabilities.Where(c => NamesOf(c).Any(n => Plain(n) == wanted)).ToArray();
        string by = "name";
        if (found.Length == 0)
        {
            found = capabilities.Where(c => NamesOf(c).Any(n => Plain(n).Contains(wanted, StringComparison.Ordinal))).ToArray();
            by = "a part of a name";
        }

        if (found.Length == 0)
        {
            found = capabilities.Where(c => SentencesOf(c).Any(s => Plain(s).Contains(wanted, StringComparison.Ordinal))).ToArray();
            by = "a word of its sentence";
        }

        var alsoCalled = _map.Contracts.Where(c => Plain(c.Name).Contains(wanted, StringComparison.Ordinal))
            .Select(c => $"contract {c.Name} (map who-uses {c.Name})")
            .Concat(_map.Resources.Where(r => Plain(r.Name).Contains(wanted, StringComparison.Ordinal))
                .Select(r => $"state {r.Name}, held by {r.HeldBy}, rule {r.Held.Rule}: {r.Held.State}"))
            .Concat(_map.Modules.Where(m => !m.IsTestCode && Plain(m.Name).Contains(wanted, StringComparison.Ordinal))
                .Select(m => $"module {m.Path}"))
            .ToList();
        string[] silent = Silent();
        var searched = new List<string>
        {
            $"names, other names and sentences of the capabilities in the module blocks and in {ModuleGate.VocabularyPath}",
        };
        var fields = new Dictionary<string, object?> { ["question"] = $"who does '{word}'" };
        if (found.Length == 0)
        {
            fields["answer"] = "no module says that it does; that is no proof that nobody does";
            fields["nearest_known"] = Words.Nearest(word, capabilities.SelectMany(NamesOf), 5);
            string[] files = _map.CodeFiles.Where(f => _map.Of(f) is { IsTestCode: false }
                && Plain(f[(f.LastIndexOf('/') + 1)..]).Contains(wanted, StringComparison.Ordinal)).ToArray();
            fields["same_word_elsewhere"] = alsoCalled.Concat(files.Take(ShownFiles).Select(f => $"file {f}"))
                .Concat(files.Length > ShownFiles ? new[] { "and more files of such a name" } : Array.Empty<string>()).ToList();
            searched.Add("names of code files, tests left out; not the code in them");
            fields["searched"] = searched;
            fields["not_known"] = NotKnown(silent, true);
            return new MapAnswer(1, fields);
        }

        fields["answer"] = string.Join("; ", found.Select(c =>
            $"{c}: {string.Join(", ", Claims().Where(o => o.Capability == c).Select(o => o.Module.Path).DefaultIfEmpty("no owner"))}"
            + (Repeats().Count(r => r.Capability == c) is > 0 and int again ? $", written again in {again} more" : string.Empty)));
        fields["found_by"] = by;
        fields["capabilities"] = found.Select(c => new Dictionary<string, object?>
        {
            ["capability"] = c,
            ["owner"] = Claims().Where(o => o.Capability == c).Select(o => $"{o.Module.Path} -- {o.Says}").ToList(),
            ["written_again_in"] = Repeats().Where(r => r.Capability == c).Select(r => $"{r.Module.Path} -- {r.Reason}").ToList(),
        }).ToList();
        fields["code"] = found.Select(ObjectOf).Distinct().Select(Traced).OfType<Dictionary<string, object?>>().ToList();
        fields["same_word_elsewhere"] = alsoCalled;
        searched.AddRange(found.Select(ObjectOf).Distinct().Select(o => _vocabulary.Objects.GetValueOrDefault(o)?.Trace is { } trace
            ? $"'{o}' in the code: the pattern {trace.Pattern} in {string.Join(", ", trace.In)} files, tests left out"
            : $"'{o}' has no pattern, so the code was not searched"));
        fields["searched"] = searched;
        fields["not_known"] = NotKnown(silent, false);
        return new MapAnswer(0, fields);
    }

    private Dictionary<string, object?>? Traced(string name) =>
        _vocabulary.Objects.GetValueOrDefault(name) is { Trace: { } trace } known
            ? new Dictionary<string, object?>
            {
                ["object"] = $"{name} -- {known.Meaning}",
                ["pattern_found_in"] = _map.Hits(trace),
            }
            : null;

    private IEnumerable<(Module Module, string Capability, string Says)> Claims() =>
        _map.Modules.Where(m => m.Block is not null).SelectMany(m => m.Block!.Can.Select(c => (m, c.Key, c.Value)));

    private IEnumerable<(Module Module, string Capability, string Reason)> Repeats() => ModuleGate.RepeatsOf(_map, _vocabulary);

    private static string ObjectOf(string capability) => capability.Split('.')[0];

    private IEnumerable<string> NamesOf(string capability) =>
        new[] { capability, ObjectOf(capability), capability.Split('.')[1] }
            .Concat(_vocabulary.Objects.GetValueOrDefault(ObjectOf(capability))?.Also ?? Array.Empty<string>());

    private IEnumerable<string> SentencesOf(string capability) =>
        Claims().Where(c => c.Capability == capability).Select(c => c.Says)
            .Append(_vocabulary.Objects.GetValueOrDefault(ObjectOf(capability))?.Meaning ?? string.Empty);

    // Letters and digits only: "mod manifest", "mod-manifest" and "ModManifest" are one word.
    private static string Plain(string text) => Regex.Replace(text, @"[^\p{L}\p{N}]", string.Empty).ToLowerInvariant();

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
            ["not_known"] = NotKnown(Silent(), true),
        });
    }

    private MapAnswer UsersOf(Contract contract)
    {
        string[] users = PartiesOf(contract).Where(m => m != contract.ProvidedBy).ToArray();
        var entries = contract.Headers.ToHashSet();
        return new MapAnswer(users.Length == 0 ? 1 : 0, new Dictionary<string, object?>
        {
            ["question"] = $"who uses the contract {contract.Name}",
            ["answer"] = users.Length == 0 ? "no module says that it does, and no import declaration shows it" : string.Join(", ", users),
            ["contract"] = ModuleMapFile.Entry(contract),
            ["declared_use"] = _map.Modules.Where(m => m.Block?.Uses.ContainsKey(contract.Name) == true)
                .Select(m => $"{m.Path} -- {m.Block!.Uses[contract.Name]}").ToList(),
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
            ["not_known"] = NotKnown(Silent(), true, "a module that keeps to a contract without a declaration and without saying so"),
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
                : kinds.Count == 0 ? "no project of the tree references it" : string.Join("; ", kinds),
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
            ["not_known"] = NotKnown(Silent(), false, "which types are used, and an assembly that is loaded or a program that is started at run time"),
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

    // --- if-changed ---

    public MapAnswer IfChanged(IReadOnlyList<string> paths)
    {
        var changes = new List<Dictionary<string, object?>>();
        var tests = new HashSet<string>(StringComparer.Ordinal);
        bool known = false;
        foreach (string path in paths)
        {
            string text = path.Replace('\\', '/').TrimEnd('/');
            string normal = PathIndex.Normalize(text) ?? text;
            PathResolution named = _map.Index.ContainsDirectory(normal) ? new PathResolution(new[] { normal }) : _map.Index.Resolve(normal);
            if (named.Match == PathMatch.Several)
            {
                return WrongUse($"'{path}' fits several files", named.Files);
            }

            bool exists = named.Match == PathMatch.One;
            Dictionary<string, object?> change = Change(exists ? named.Files[0] : normal, exists, tests, out bool answered);
            known |= answered;
            changes.Add(change);
        }

        return new MapAnswer(known ? 0 : 1, new Dictionary<string, object?>
        {
            ["question"] = $"what a change of {string.Join(", ", paths)} can touch",
            ["answer"] = !known ? "none of the paths belongs to a module or is read by a build"
                : tests.Count == 0 ? "no test project references what they belong to"
                : $"run {string.Join(", ", tests.Where(t => _map.At(t)!.RunsByTestCommand).OrderBy(t => t, StringComparer.Ordinal).DefaultIfEmpty("nothing by dotnet test"))}",
            ["changes"] = changes,
            ["searched"] = new[]
            {
                "the module of each path, who references it, its contracts and their users, the patterns of the vocabulary, the test projects of all of them",
            },
            ["not_known"] = NotKnown(Silent(), false,
                "whether a contract really changed", "callers inside the code, and what is found at run time by a name or a path",
                "tests that are no project, such as the self-test of the native kernel"),
        });
    }

    private Dictionary<string, object?> Change(string path, bool exists, HashSet<string> tests, out bool answered)
    {
        Module? module = _map.Of(path);
        List<string> compiledBy = _map.Modules.Where(m => m.Project?.LinkedSources.Contains(path) == true).Select(m => m.Path).ToList();
        List<string> builtWith = _map.Modules.Where(m => m.Project is not null && m.Project.File != path && m.Project.ReadFiles.Contains(path))
            .Select(m => m.Path).ToList();
        answered = module is not null || builtWith.Count + compiledBy.Count > 0;
        var change = new Dictionary<string, object?>
        {
            ["path"] = exists ? path : $"{path} (not in the tree: removed, or mistyped)",
            ["read_by_the_build_of"] = builtWith,
            ["compiled_also_by"] = compiledBy,
        };
        tests.UnionWith(compiledBy.Concat(builtWith).SelectMany(TestProjectsOf));
        if (module is null)
        {
            change["module"] = answered ? null : "none; the map does not know who reads it";
            return change;
        }

        // A directory without a project of its own is compiled, referenced and tested with the project around it.
        Module project = module.PartOf is { } around ? _map.At(around)! : module;
        Module speaker = _map.SpeakerFor(module);
        change["module"] = $"{module.Path} ({module.Kind})";
        change["described_by"] = speaker.Block is not null ? speaker.Document : $"no block; {speaker.Document ?? "no document"}";
        bool Stated(Contract contract) =>
            contract.Place.File == path || contract.Headers.Contains(path) || contract.Mirrors.Any(m => m.Place.File == path);
        List<Contract> contracts = _map.Contracts.Where(c => Stated(c) || c.ProvidedBy == speaker.Path).ToList();
        change["contracts"] = contracts.Select(c => new Dictionary<string, object?>
        {
            ["contract"] = c.Name + (Stated(c) ? " -- this file states it" : " -- of the same module"),
            ["other_parties"] = PartiesOf(c).Where(m => m != module.Path).ToList(),
        }).ToList();

        // A file that states a contract concerns the parties of that one; any other file may carry out each of them.
        string[] parties = (contracts.Any(Stated) ? contracts.Where(Stated) : contracts).SelectMany(PartiesOf).Where(m => m != module.Path).ToArray();
        change["same_rule_also_in"] = exists && !module.IsTestCode && _map.Index.ContainsFile(path) ? SameRule(path) : null;
        change["holds"] = _map.Resources.Where(r => r.HeldBy == speaker.Path).Select(r => $"{r.Name} ({r.Held.Rule})").ToList();
        change["referenced_by"] = _map.Modules.Where(m => !m.IsTestCode && m.References.Any(r => r.Target == project.Path && r.Kind == ReferenceKind.Real))
            .Select(m => m.Path).ToList();
        tests.UnionWith(TestProjectsOf(module.Path).Concat(parties.SelectMany(TestProjectsOf)));
        change["tests_of_the_module"] = TestsOf(new[] { module.Path });
        change["tests_of_the_other_parties"] = TestsOf(parties);
        return change;
    }

    private List<Dictionary<string, object?>> SameRule(string path)
    {
        string text = _map.Read(path);
        string extension = path[(path.LastIndexOf('.') + 1)..];
        return _vocabulary.Objects.Where(o => o.Value.Trace is { } trace && trace.In.Contains(extension) && trace.Pattern.IsMatch(text))
            .Select(o => new Dictionary<string, object?>
            {
                ["object"] = $"{o.Key} -- {o.Value.Meaning}",
                ["files"] = _map.Hits(o.Value.Trace!).Where(f => f != path).ToList(),
            })
            .Where(o => ((List<string>)o["files"]!).Count > 0).ToList();
    }

    // The test projects that name a module, or the project around it, or are the module.
    private IEnumerable<string> TestProjectsOf(string path)
    {
        Module module = _map.At(path)!;
        return module.Kind == "test" ? new[] { path } : module.PartOf is { } around ? _map.At(around)!.TestedBy : module.TestedBy;
    }

    private Dictionary<string, object?>? TestsOf(IEnumerable<string> modules)
    {
        List<Module> projects = modules.SelectMany(TestProjectsOf).Distinct().OrderBy(t => t, StringComparer.Ordinal).Select(t => _map.At(t)!).ToList();
        return projects.Count == 0 ? null : new Dictionary<string, object?>
        {
            ["dotnet_test"] = projects.Where(p => p.RunsByTestCommand).Select(p => p.Path).ToList(),
            ["started_by_hand"] = projects.Where(p => !p.RunsByTestCommand).Select(p => p.Path).ToList(),
        };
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

        return new MapAnswer(0, new Dictionary<string, object?>
        {
            ["question"] = name is null ? "which project references which" : $"what {modules[0].Path} references",
            ["answer"] = name is null
                ? "the projects outside tests/, each with what its code names"
                : string.Join(", ", ReferencesOf(modules[0], ReferenceKind.Real).DefaultIfEmpty(modules[0].PartOf is { } around ? $"what {around} references" : "nothing")),
            ["modules"] = modules.Select(m => name is not null ? ModuleMapFile.Entry(m) : new Dictionary<string, object?>
            {
                ["module"] = $"{m.Path} ({m.Kind})",
                ["references"] = ReferencesOf(m, ReferenceKind.Real).DefaultIfEmpty("nothing").ToList(),
                ["built_after"] = ReferencesOf(m, ReferenceKind.BuildOrder).ToList(),
                ["analyzed_by"] = ReferencesOf(m, ReferenceKind.Analyzer).ToList(),
                ["shows_internals_to"] = m.Project!.Friends,
            }).ToList(),
            ["searched"] = searched,
            ["not_known"] = new[] { "what a mod loads at run time by its manifest" + (name is null ? "; test projects and fixtures are left out, ask for one by its name" : string.Empty) },
        });
    }

    private static IEnumerable<string> ReferencesOf(Module module, ReferenceKind kind) =>
        module.References.Where(r => r.Kind == kind)
            .Select(r => r.Target[(r.Target.LastIndexOf('/') + 1)..] + (r.When is null ? string.Empty : $" when {r.When}"));

    // --- shared ---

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

    private List<string> NotKnown(string[] silent, bool all, params string[] more)
    {
        var notKnown = new List<string>(more);
        if (silent.Length > 0)
        {
            notKnown.Add("what these modules can do, use or hold, because they have no block: "
                + (all ? string.Join(", ", silent) : $"see without_block in {ModuleGate.VocabularyPath}"));
        }

        return notKnown;
    }

    private static MapAnswer WrongUse(string problem, IEnumerable<string> known) =>
        new(2, new Dictionary<string, object?> { ["wrong_use"] = problem, ["choose"] = known.ToList() });
}
