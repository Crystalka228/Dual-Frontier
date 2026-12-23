using System.Text.RegularExpressions;

namespace DualFrontier.Governance;

/// <summary>
/// G-MODULE -- what the module blocks say holds together and fits the tree
/// (FRAMEWORK 14.5). A block or a vocabulary that cannot be read as written is an
/// Error, and so are a module that has no block and is not listed as such, and a
/// new entry of that list: a sync that wrote the map over any of them would make
/// the next run believe it, and the list could grow. Every other finding is
/// a Report. The gate is inert in a root without a vocabulary and without a block.
/// </summary>
public static class ModuleGate
{
    public const string VocabularyPath = "docs/governance/CAPABILITIES.yaml";
    public const string MapPath = "docs/governance/MODULE_MAP.yaml";

    /// <summary>What one run of the gate found, and the map it judged; no map when the gate is inert.</summary>
    public sealed record Result(ModuleMap? Map, CapabilityVocabulary? Vocabulary, IReadOnlyList<Finding> Findings);

    public static Result Run(string root, PathIndex index, IReadOnlyList<Frontmatter> docs)
    {
        var findings = new List<Finding>();
        ModuleMap map = ModuleMap.Derive(root, index, docs);
        findings.AddRange(map.Findings);
        CapabilityVocabulary? vocabulary = CapabilityVocabulary.Load(RepoPaths.CapabilitiesPath(root),
            message => findings.Add(new Finding(GateCatalog.Module, Severity.Error, VocabularyPath, message)));
        if (vocabulary is null)
        {
            foreach (Module module in map.Modules.Where(m => m.Block is not null))
            {
                findings.Add(Report(module, $"has a module block, and {VocabularyPath} is absent"));
            }

            return new Result(null, null, findings);
        }

        string written = RepoPaths.ModuleMapPath(root);
        findings.AddRange(Check(map, vocabulary, File.Exists(written) ? File.ReadAllText(written) : null));
        return new Result(map, vocabulary, findings);
    }

    /// <summary>The finding of a written map that is not what the tree gives; <c>sync</c> settles it.</summary>
    public static Finding? Stale(string root, ModuleMap map)
    {
        string path = RepoPaths.ModuleMapPath(root);
        string? written = File.Exists(path) ? File.ReadAllText(path).Replace("\r\n", "\n") : null;
        return written == ModuleMapFile.Render(map)
            ? null
            : new Finding(GateCatalog.Module, Severity.Report, MapPath,
                written is null ? "is absent; run sync" : "is not what the tree gives; run sync");
    }

    /// <summary>
    /// The rules over a map; <paramref name="written"/> is the map file of the last sync, or null, and tells
    /// only whether the list of modules without a block grew.
    /// </summary>
    public static IReadOnlyList<Finding> Check(ModuleMap map, CapabilityVocabulary vocabulary, string? written)
    {
        var findings = new List<Finding>();
        findings.AddRange(UnreadProjects(map));
        findings.AddRange(ListOfModulesWithoutBlock(map, vocabulary, written));
        if (map.Modules.Any(m => m.Block is not null))
        {
            findings.AddRange(OneOwner(map));
            findings.AddRange(KnownWords(map, vocabulary));
            findings.AddRange(Repetitions(map, vocabulary));
            findings.AddRange(Traces(map, vocabulary));
            findings.AddRange(Pointers(map));
            findings.AddRange(Versions(map));
        }
        else if (vocabulary.Objects.Count > 0)
        {
            findings.Add(new Finding(GateCatalog.Module, Severity.Monitor, VocabularyPath,
                "no module has a block yet, so its words and patterns are not judged"));
        }

        return findings;
    }

    /// <summary>What each module repeats: its block says it, or the list of those that have none yet.</summary>
    public static IEnumerable<(Module Module, string Capability, string Reason)> RepeatsOf(ModuleMap map, CapabilityVocabulary vocabulary) =>
        map.Modules.SelectMany(m => (m.Block?.Repeats ?? vocabulary.WithoutBlock.GetValueOrDefault(m.Path) ?? new Dictionary<string, string>())
            .Select(r => (m, r.Key, r.Value)));

    private static IEnumerable<Finding> UnreadProjects(ModuleMap map)
    {
        foreach (Module module in map.Modules.Where(m => m.Project is not null))
        {
            foreach (string entry in module.Project!.Unread)
            {
                yield return Report(module, $"the map has a gap: {entry}");
            }

            if (module.Project.ModuleKind is { } kind && !ModuleMap.Kinds.Contains(kind))
            {
                yield return Report(module, $"ModuleKind '{kind}' is none of {string.Join(", ", ModuleMap.Kinds)}");
            }
        }
    }

    private static IEnumerable<Finding> ListOfModulesWithoutBlock(ModuleMap map, CapabilityVocabulary vocabulary, string? written)
    {
        IReadOnlySet<string>? before = written is null ? null : ModuleMapFile.WithoutBlock(written);
        foreach (Module module in map.Modules.Where(m => m.NeedsBlock && !m.IsDescribed && !vocabulary.WithoutBlock.ContainsKey(m.Path)))
        {
            yield return new Finding(GateCatalog.Module, Severity.Error, module.Document ?? module.Path, module.Document is null
                ? "no module block speaks for it: write a module document, or name it under covers of another"
                : "has no module block, so it says nothing of what it can do");
        }

        foreach (string path in vocabulary.WithoutBlock.Keys)
        {
            Module? module = map.At(path);
            if (module is null || !module.NeedsBlock)
            {
                yield return Listed(path, Severity.Report, "is no module that needs a block; take it off the list");
            }
            else if (module.IsDescribed)
            {
                yield return Listed(path, Severity.Report, "has a block now; take it off the list");
            }
            else if (before?.Contains(path) == false)
            {
                yield return Listed(path, Severity.Error,
                    $"is new on the list, which may only shrink: {MapPath} does not show it without a block. Write its block");
            }
        }

        if (before is null && vocabulary.WithoutBlock.Count > 0)
        {
            yield return new Finding(GateCatalog.Module, Severity.Monitor, VocabularyPath,
                $"{MapPath} is absent or no map, so nobody can tell whether without_block grew");
        }
    }

    private static IEnumerable<Finding> OneOwner(ModuleMap map)
    {
        var claims = map.Modules.Where(m => m.Block is not null)
            .SelectMany(m => m.Block!.Can.Keys.Select(name => (Module: m, What: "capability", Name: name))
                .Concat(m.Block.Provides.Keys.Select(name => (Module: m, What: "contract", Name: name)))
                .Concat(m.Block.Holds.Keys.Select(name => (Module: m, What: "state", Name: name))));
        foreach (var claim in claims.GroupBy(c => (c.What, c.Name)).Where(g => g.Count() > 1))
        {
            foreach (Module module in claim.Skip(1).Select(c => c.Module))
            {
                yield return Report(module, $"claims the {claim.Key.What} {claim.Key.Name}, which {claim.First().Module.Path} has: one of them owns it"
                    + (claim.Key.What == "capability" ? ", the other names it under repeats" : string.Empty));
            }
        }
    }

    private static IEnumerable<Finding> KnownWords(ModuleMap map, CapabilityVocabulary vocabulary)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach ((Module module, string capability) in map.Modules.SelectMany(m => (m.Block?.Can.Keys ?? Array.Empty<string>()).Select(c => (m, c)))
                     .Concat(RepeatsOf(map, vocabulary).Select(r => (r.Module, r.Capability))))
        {
            string[] words = capability.Split('.');
            used.UnionWith(words);
            if (!vocabulary.Objects.ContainsKey(words[0]))
            {
                yield return Report(module, Unknown(capability, words[0], "object", vocabulary.Objects.Keys));
            }

            if (!vocabulary.Verbs.Contains(words[1]))
            {
                yield return Report(module, Unknown(capability, words[1], "verb", vocabulary.Verbs));
            }
        }

        foreach (string word in vocabulary.Objects.Keys.Concat(vocabulary.Verbs).Except(used))
        {
            yield return new Finding(GateCatalog.Module, Severity.Report, VocabularyPath, $"no module uses the word '{word}'; take it out");
        }
    }

    private static string Unknown(string capability, string word, string what, IEnumerable<string> known) =>
        $"{capability}: '{word}' is no {what} of {VocabularyPath} (nearest: {string.Join(", ", Words.Nearest(word, known, 3))})";

    private static IEnumerable<Finding> Repetitions(ModuleMap map, CapabilityVocabulary vocabulary)
    {
        foreach ((Module module, string capability, _) in RepeatsOf(map, vocabulary))
        {
            if (!map.Modules.Any(m => m != module && m.Block?.Can.ContainsKey(capability) == true))
            {
                yield return Report(module, $"repeats {capability}, which no other module owns");
            }
        }
    }

    private static IEnumerable<Finding> Traces(ModuleMap map, CapabilityVocabulary vocabulary)
    {
        var allowed = map.Modules.SelectMany(m => (m.Block?.Can.Keys ?? Array.Empty<string>()).Select(c => (m.Path, Object: c.Split('.')[0])))
            .Concat(RepeatsOf(map, vocabulary).Select(r => (r.Module.Path, Object: r.Capability.Split('.')[0])))
            .ToHashSet();
        foreach ((string name, VocabularyObject known) in vocabulary.Objects.Where(o => o.Value.Trace is not null))
        {
            IReadOnlyList<string> hits = Array.Empty<string>();
            string? stopped = null;
            try
            {
                hits = map.Hits(known.Trace!);
            }
            catch (RegexMatchTimeoutException)
            {
                stopped = $"objects.{name}.trace takes too long on this tree";
            }

            if (stopped is not null)
            {
                yield return new Finding(GateCatalog.Module, Severity.Report, VocabularyPath, stopped);
            }

            foreach (string file in hits)
            {
                Module module = map.Of(file)!;
                if (!allowed.Contains((module.Path, name)) && !allowed.Contains((map.SpeakerFor(module).Path, name)))
                {
                    string owner = map.Modules.FirstOrDefault(m => m.Block?.Can.Keys.Any(c => c.StartsWith(name + ".", StringComparison.Ordinal)) == true)?.Path
                        ?? "nobody";
                    yield return new Finding(GateCatalog.Module, Severity.Report, file,
                        $"looks like a second '{name}' ({known.Meaning}), which {owner} owns: use that one, or name it under repeats with the reason");
                }
            }
        }
    }

    private static IEnumerable<Finding> Pointers(ModuleMap map)
    {
        var provided = map.Contracts.ToLookup(c => c.Name, StringComparer.Ordinal);
        foreach (Module module in map.Modules.Where(m => m.Block is not null))
        {
            ModuleBlock block = module.Block!;
            foreach (string covered in block.Covers)
            {
                if (map.At(covered) is not { Project: not null } project || project == module)
                {
                    yield return Report(module, $"covers '{covered}', which is no other project of the tree");
                }
                else if (project.Block is not null)
                {
                    yield return Report(module, $"covers {covered}, which has a block of its own");
                }
                else if (project.CoveredBy != module.Path)
                {
                    yield return Report(module, $"covers {covered}, which {project.CoveredBy} covers");
                }
            }

            foreach ((string contract, string place) in block.Provides.Concat(block.Mirrors))
            {
                VersionPlace? found = map.Contracts.Where(c => c.Name == contract)
                    .SelectMany(c => c.Mirrors.Where(m => m.Module == module.Path).Select(m => m.Place)
                        .Concat(c.ProvidedBy == module.Path ? new[] { c.Place } : Array.Empty<VersionPlace>()))
                    .FirstOrDefault(p => p.Text == place);
                if (found is { IsNone: false, Version: null })
                {
                    yield return Report(module, found.File is null
                        ? $"{contract}: '{place}' names no single file"
                        : $"{contract}: '{place}' names no version: {found.File} does not give a value to each constant that is named");
                }
            }

            foreach (string contract in block.Mirrors.Keys.Where(c => provided[c].All(p => p.ProvidedBy == module.Path)))
            {
                yield return Report(module, $"mirrors {contract}, which no other module provides");
            }

            foreach (string used in block.Uses.Keys)
            {
                if (!provided.Contains(used) && map.At(used) is null)
                {
                    yield return Report(module, $"uses '{used}', which is neither a contract nor the path of a module");
                }
                else if (module.References.Any(r => r.Target == used && r is { Kind: ReferenceKind.Real, When: null })
                    || provided[used].Any(c => c.Headers.Count > 0 && c.Headers.Any(h => module.Imports.ContainsKey(map.Of(h)!.Path))))
                {
                    yield return Report(module, $"uses {used}: the code shows that already, take it out");
                }
            }
        }
    }

    private static IEnumerable<Finding> Versions(ModuleMap map)
    {
        foreach (Contract contract in map.Contracts)
        {
            foreach (ContractMirror mirror in contract.Mirrors.Where(m => m.Place.Version is not null))
            {
                // A copy may keep fewer numbers than the original, never other ones.
                if (contract.Place.IsNone || (contract.Place.Version is { } version
                    && !(version + ".").StartsWith(mirror.Place.Version + ".", StringComparison.Ordinal)))
                {
                    yield return new Finding(GateCatalog.Module, Severity.Report, mirror.Place.File!,
                        $"has version {mirror.Place.Version} of {contract.Name}, and {contract.Place.File ?? contract.ProvidedBy} has {contract.Place.Version ?? "none"}");
                }
            }
        }
    }

    private static Finding Report(Module module, string message) =>
        new(GateCatalog.Module, Severity.Report, module.Document ?? module.Path, message);

    private static Finding Listed(string path, Severity severity, string message) =>
        new(GateCatalog.Module, severity, VocabularyPath, $"without_block: {path} {message}");
}
