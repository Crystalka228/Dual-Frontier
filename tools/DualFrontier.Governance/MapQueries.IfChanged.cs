using System.Text.RegularExpressions;

namespace DualFrontier.Governance;

public sealed partial class MapQueries
{
    private static readonly Regex DeclaredType = new(
        @"^[ \t]*(?:\[[^\]]*\]\s*)*(?:(?:public|internal|protected|file|static|sealed|abstract|readonly|ref|partial|unsafe)\s+)*" +
        @"(?:class|struct|interface|enum|record(?:\s+(?:class|struct))?)\s+(?<name>\w+)", RegexOptions.Multiline);

    /// <summary>Test projects by the way that leads to them.</summary>
    private sealed class TestWays
    {
        public readonly SortedSet<string> NameIt = new(StringComparer.Ordinal);
        public readonly SortedSet<string> NameAParty = new(StringComparer.Ordinal);
        public readonly SortedSet<string> ReachIt = new(StringComparer.Ordinal);
        public readonly List<string> ByText = new();
    }

    public MapAnswer IfChanged(IReadOnlyList<string> paths)
    {
        var changes = new List<Dictionary<string, object?>>();
        var ways = new TestWays();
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
            changes.Add(Change(exists ? named.Files[0] : normal, exists, ways, out bool answered));
            known |= answered;
        }

        return new MapAnswer(known ? 0 : 1, new Dictionary<string, object?>
        {
            ["question"] = $"what a change of {string.Join(", ", paths)} can touch",
            ["answer"] = AnswerOf(ways, known),
            ["changes"] = changes,
            ["searched"] = new[]
            {
                "the module of each path, the project references to it, straight and through other projects, its contracts and their users, the patterns of the vocabulary",
                "by text: project files that name the path, and test files that name a type or an entry point of the file, or the path",
            },
            ["not_known"] = NotKnown(
                "whether a contract really changed",
                "callers inside the code, and what is found at run time by a name or a path",
                "tests that find their subject by a path they put together, as those of the published game do",
                "tests that are no project, such as the self-test of the native kernel"),
            [MapAnswer.SilentModules] = Silent(),
        });
    }

    private string AnswerOf(TestWays ways, bool known)
    {
        ways.NameAParty.ExceptWith(ways.NameIt);
        ways.ReachIt.ExceptWith(ways.NameIt.Concat(ways.NameAParty));
        string[] groups = new (IReadOnlyCollection<string> Tests, string Words)[]
            {
                (ways.NameIt, "run {0}, which name the module"),
                (ways.NameAParty, "run {0}, which name a party to its contracts"),
                (ways.ReachIt, "reached through other projects: {0}"),
                (ways.ByText, "a text search finds a type of it, or its name, in {0}"),
            }
            .Where(g => g.Tests.Count > 0).Select(g => string.Format(g.Words, string.Join(", ", g.Tests))).ToArray();
        return groups.Length > 0 ? string.Join("; ", groups)
            : known ? "the map found no test project that leads there"
            : "the map found neither a module that holds a path nor a project file that names it";
    }

    private Dictionary<string, object?> Change(string path, bool exists, TestWays ways, out bool answered)
    {
        Module? module = _map.Of(path);
        List<string> compiledBy = _map.Modules.Where(m => m.Project?.LinkedSources.Contains(path) == true).Select(m => m.Path).ToList();
        List<string> builtWith = _map.Modules.Where(m => m.Project is not null && m.Project.File != path && m.Project.ReadFiles.Contains(path))
            .Select(m => m.Path).ToList();
        List<string> projectFiles = ProjectFilesNaming(path);
        (string what, List<string> byText) = TestsNaming(path, exists);
        answered = module is not null || builtWith.Count + compiledBy.Count + projectFiles.Count > 0;
        ways.NameIt.UnionWith(Runnable(compiledBy.Concat(builtWith).SelectMany(TestProjectsOf)));
        ways.ByText.AddRange(byText.Except(ways.ByText).ToList());
        var change = new Dictionary<string, object?>
        {
            ["path"] = exists ? path : $"{path} (not in the tree: removed, or mistyped)",
            ["module"] = module is null ? "the map found no module that holds it" : $"{module.Path} ({module.Kind})",
            ["read_by_the_build_of"] = builtWith,
            ["compiled_also_by"] = compiledBy,
            ["named_in_project_files"] = projectFiles,
        };
        if (module is not null)
        {
            Fill(change, module, path, exists, ways);
        }

        change[$"tests_whose_files_name_{what}"] = byText;
        return change;
    }

    private void Fill(Dictionary<string, object?> change, Module module, string path, bool exists, TestWays ways)
    {
        // A directory without a project of its own is compiled, referenced and tested with the project around it.
        Module project = module.PartOf is { } around ? _map.At(around)! : module;
        Module speaker = _map.SpeakerFor(module);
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
        ways.NameIt.UnionWith(Runnable(TestProjectsOf(module.Path)));
        ways.NameAParty.UnionWith(Runnable(parties.SelectMany(TestProjectsOf)));
        ways.ReachIt.UnionWith(Runnable(ReachedTests(parties.Append(module.Path))));
        change["started_by_hand"] = parties.Append(module.Path).SelectMany(TestProjectsOf).Distinct()
            .Where(t => !_map.At(t)!.RunsByTestCommand).OrderBy(t => t, StringComparer.Ordinal).ToList();
    }

    private IEnumerable<string> Runnable(IEnumerable<string> tests) => tests.Where(t => _map.At(t)!.RunsByTestCommand);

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

    // What stands under a project is found through its references; this is for the files and directories a build takes by name.
    private List<string> ProjectFilesNaming(string path)
    {
        if (_map.At(path) is not null || path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".csproj", StringComparison.Ordinal))
        {
            return new List<string>();
        }

        // A project file writes either slash, and behind a directory there is one.
        string end = _map.Index.ContainsDirectory(path) ? @"[\\/]" : @"(?![\w.-])";
        var named = new Regex($@"(?<![\w.-]){Regex.Escape(path[(path.LastIndexOf('/') + 1)..])}{end}");
        return _map.Index.Files.Where(f => f != path && IsProjectFile(f) && named.IsMatch(_map.Read(f))).ToList();
    }

    private static bool IsProjectFile(string file) =>
        file[(file.LastIndexOf('/') + 1)..] is "CMakeLists.txt" || file[(file.LastIndexOf('.') + 1)..] is "csproj" or "props" or "targets";

    /// <summary>
    /// The test projects whose code names what the path holds, most files first: the types a C# file declares, the entry
    /// points of a header or a C++ file, and for anything else the name itself.
    /// </summary>
    private (string What, List<string> Tests) TestsNaming(string path, bool exists)
    {
        string last = path[(path.LastIndexOf('/') + 1)..];
        (string what, IEnumerable<string> names) = !exists || _map.Index.ContainsDirectory(path)
            ? ("the_path", new[] { _map.At(path)?.Project is { } project ? project.File[(project.File.LastIndexOf('/') + 1)..] : last })
            : path[(path.LastIndexOf('.') + 1)..] switch
            {
                "cs" => ("a_type_of_the_file", DeclaredType.Matches(_map.Read(path)).Select(m => m.Groups["name"].Value)),
                "h" or "cpp" => ("an_entry_point_of_the_file", CAbi.Exports(_map.Read(path))),
                _ => ("the_path", new[] { last }),
            };
        string any = string.Join('|', names.Distinct().Select(Regex.Escape));
        if (any.Length == 0)
        {
            return (what, new List<string>());
        }

        var named = new Regex(what == "the_path" ? $@"(?<![\w.-]){any}(?![\w-])" : $@"\b(?:{any})\b");
        return (what, _map.CodeFiles.Where(f => f != path && _map.Of(f) is { IsTestCode: true } && named.IsMatch(_map.Read(f)))
            .GroupBy(f => _map.Of(f)!.Path)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => $"{g.Key} ({g.Count()} {(g.Count() == 1 ? "file" : "files")})").ToList());
    }
}
