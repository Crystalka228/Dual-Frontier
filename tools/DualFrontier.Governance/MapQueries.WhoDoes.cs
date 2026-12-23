namespace DualFrontier.Governance;

public sealed partial class MapQueries
{
    private const int ShownFiles = 10;
    private const int ShownNeighbours = 5;

    // The files somebody writes a function in.
    private static readonly string[] SourceKinds = { "cs", "cpp", "h", "sh", "ps1", "comp", "vert", "frag", "props", "targets" };

    /// <summary>
    /// Who can do a thing. A neighbour is not called the owner: when the words met only the object and not
    /// the verb, the answer says what is known to be done with it. The files whose name holds a word are always
    /// shown, because most code stands in modules that say nothing yet.
    /// </summary>
    public MapAnswer WhoDoes(string question)
    {
        var search = new CapabilitySearch(question);
        if (search.IsEmpty)
        {
            return WrongUse($"'{question}' holds no word to look for", Usage.Split('\n'));
        }

        string[] capabilities = Claims().Select(c => c.Capability).Concat(Repeats().Select(r => r.Capability))
            .Distinct().OrderBy(c => c, StringComparer.Ordinal).ToArray();
        ILookup<CapabilityMatch, string> found = capabilities
            .Select(c => (Capability: c, Match: search.Match(c, OtherNamesOf(ObjectOf(c)), SentencesOf(c))))
            .Where(c => c.Match is not null)
            .ToLookup(c => c.Match!.Value, c => c.Capability);
        string[] verb = found[CapabilityMatch.Verb].ToArray();
        string[] sameObject = found[CapabilityMatch.Object].ToArray();
        string[] sentence = found[CapabilityMatch.Sentence].ToArray();
        string[] byName = verb.Concat(sameObject).ToArray();
        List<string> neighbours = verb.Length + sameObject.Length + sentence.Length > 0 ? new List<string>() : NeighboursOf(search, capabilities);
        IReadOnlyList<string> files = FilesNamedLike(search, out int more, out bool everyWord);
        string[] objects = byName.Select(ObjectOf).Distinct().ToArray();

        var answer = new List<string>();
        if (everyWord && verb.Length == 0)
        {
            answer.Add("files have that name: " + (files.Count > 3 ? "see below" : string.Join(", ", files)));
        }

        if (verb.Length > 0)
        {
            answer.Add(string.Join("; ", verb.Select(c => $"{c}: {OwnerOf(c)}"
                + (Repeats().Any(r => r.Capability == c) ? ", and written again elsewhere" : string.Empty))));
        }

        if (sameObject.Length > 0)
        {
            answer.Add((verb.Length > 0 ? "also " : string.Empty) + string.Join("; ", sameObject.GroupBy(ObjectOf).Select(g =>
                $"known to be done with '{g.Key}': {string.Join(", ", g.Select(c => c.Split('.')[1]))}"))
                + (verb.Length > 0 ? string.Empty : "; no module says that it does anything else with it"));
        }

        if (sentence.Length > 0)
        {
            answer.Add((byName.Length > 0 ? "the words stand also in" : "no capability has that name; the words stand in")
                + $" the sentence of {string.Join(", ", sentence)}");
        }

        if (answer.Count == 0)
        {
            answer.Add("no module that has a block says that it does; that is no proof that nobody does");
        }

        if (neighbours.Count > 0)
        {
            answer.Add("some of the words fit the capabilities below");
        }

        if (files.Count > 0 && !everyWord && verb.Length == 0)
        {
            answer.Add("look into the files below, whose names hold some of the words");
        }

        var searched = new List<string>
        {
            $"names, other names and sentences of the capabilities in the module blocks and in {ModuleGate.VocabularyPath}; each word of the question has to begin a word there",
            "names of source files, those of the test projects left out; not the code in them",
        };
        searched.AddRange(objects.Where(o => _vocabulary.Objects.GetValueOrDefault(o)?.Trace is not null)
            .Select(o => $"the code, by the pattern of '{o}' in {string.Join(", ", _vocabulary.Objects[o].Trace!.In)} files, tests left out"));
        string[] without = objects.Where(o => _vocabulary.Objects.GetValueOrDefault(o)?.Trace is null).ToArray();
        if (without.Length > 0)
        {
            searched.Add($"not the code for {string.Join(", ", without)}, which has no pattern");
        }

        return new MapAnswer(byName.Length + sentence.Length == 0 ? 1 : 0, new Dictionary<string, object?>
        {
            ["question"] = $"who does '{question}'",
            ["answer"] = string.Join(". ", answer),
            ["by_name"] = verb.Select(Described).ToList(),
            ["same_object_other_act"] = sameObject.Select(Described).ToList(),
            ["by_sentence"] = sentence.Select(Described).ToList(),
            ["fit_some_of_the_words"] = neighbours,
            ["files_of_that_name"] = more == 0 ? files : files.Append($"and {more} more by one word or another").ToList(),
            ["code_by_pattern"] = objects.Where(o => _vocabulary.Objects.GetValueOrDefault(o)?.Trace is not null)
                .ToDictionary(o => o, object? (o) => _map.Hits(_vocabulary.Objects[o].Trace!)),
            ["same_word_elsewhere"] = _map.Contracts.Where(c => search.IsIn(c.Name))
                .Select(c => $"contract {c.Name} (map who-uses {c.Name})")
                .Concat(_map.Resources.Where(r => search.IsIn(r.Name))
                    .Select(r => $"state {r.Name}, held by {r.HeldBy}, rule {r.Held.Rule}: {r.Held.State}"))
                .Concat(_map.Modules.Where(m => !m.IsTestCode && search.IsIn(m.Name)).Select(m => $"module {m.Path}"))
                .ToList(),
            ["searched"] = searched,
            ["not_known"] = NotKnown(),
            [MapAnswer.SilentModules] = Silent(),
        });
    }

    private Dictionary<string, object?> Described(string capability) => new()
    {
        [capability] = Claims().Where(o => o.Capability == capability).Select(o => $"{o.Module.Path} -- {o.Says}").DefaultIfEmpty("nobody owns it").First(),
        ["written_again_in"] = Repeats().Where(r => r.Capability == capability).Select(r => $"{r.Module.Path} -- {r.Reason}").ToList(),
    };

    private string OwnerOf(string capability) =>
        Claims().Where(o => o.Capability == capability).Select(o => o.Module.Path).DefaultIfEmpty("nobody").First();

    // Not a hit, because a word is missing: but "hash a string" has to lead to who hashes names.
    private List<string> NeighboursOf(CapabilitySearch search, string[] capabilities)
    {
        var some = capabilities
            .Select(c => (Capability: c, Words: search.Found(OtherNamesOf(ObjectOf(c)).Append(c).Concat(SentencesOf(c))),
                InName: search.Found(OtherNamesOf(ObjectOf(c)).Append(c)).Count, InOwnName: search.Found(new[] { c }).Count))
            .Where(c => c.InName > 0).ToList();
        int most = some.Select(c => c.Words.Count).DefaultIfEmpty().Max();
        return some.Where(c => c.Words.Count == most).OrderByDescending(c => c.InOwnName).ThenByDescending(c => c.InName).ThenBy(c => c.Capability, StringComparer.Ordinal)
            .Take(ShownNeighbours).Select(c => $"{c.Capability} ({string.Join(", ", c.Words)}): {OwnerOf(c.Capability)} -- {SentencesOf(c.Capability).First()}").ToList();
    }

    // The names that hold the most words. Each word gives a name in turn, the rarest first, so that a common word
    // does not fill the list.
    private IReadOnlyList<string> FilesNamedLike(CapabilitySearch search, out int more, out bool everyWord)
    {
        List<(string File, IReadOnlyList<string> Words)> files = _map.Index.Files
            .Where(f => SourceKinds.Contains(f[(f.LastIndexOf('.') + 1)..]) && _map.Of(f) is null or { IsTestCode: false })
            .Select(f => (File: f, Words: search.FoundInFile(f[(f.LastIndexOf('/') + 1)..f.LastIndexOf('.')])))
            .Where(f => f.Words.Count > 0).ToList();
        ILookup<string, string> holders = files.SelectMany(f => f.Words).ToLookup(w => w);
        int most = files.Select(f => f.Words.Count).DefaultIfEmpty().Max();
        List<string> shown = files.Where(f => f.Words.Count == most)
            .GroupBy(f => f.Words.MinBy(w => holders[w].Count())!)
            .OrderBy(g => holders[g.Key].Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
            .SelectMany((g, rank) => g.Select((f, turn) => (f.File, turn, rank)))
            .OrderBy(f => f.turn).ThenBy(f => f.rank)
            .Select(f => f.File).Take(ShownFiles).ToList();
        more = files.Count - shown.Count;
        everyWord = most == search.Wanted.Count;
        return shown;
    }

    private IEnumerable<(Module Module, string Capability, string Says)> Claims() =>
        _map.Modules.Where(m => m.Block is not null).SelectMany(m => m.Block!.Can.Select(c => (m, c.Key, c.Value)));

    private IEnumerable<(Module Module, string Capability, string Reason)> Repeats() => ModuleGate.RepeatsOf(_map, _vocabulary);

    private static string ObjectOf(string capability) => capability.Split('.')[0];

    private IEnumerable<string> OtherNamesOf(string name) => _vocabulary.Objects.GetValueOrDefault(name)?.Also ?? Array.Empty<string>();

    private IEnumerable<string> SentencesOf(string capability) =>
        Claims().Where(c => c.Capability == capability).Select(c => c.Says)
            .Append(_vocabulary.Objects.GetValueOrDefault(ObjectOf(capability))?.Meaning ?? string.Empty);
}
