using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Serialization;

namespace DualFrontier.Governance;

/// <summary>A pattern typical of the code that does something with an object, and the kinds of file it is for.</summary>
public sealed record Trace(Regex Pattern, IReadOnlyList<string> In);

/// <summary>One thing the project does something with.</summary>
/// <param name="Meaning">One line.</param>
/// <param name="Also">Other names somebody may look for it by.</param>
/// <param name="Trace">Null when no pattern is typical enough.</param>
public sealed record VocabularyObject(string Meaning, IReadOnlyList<string> Also, Trace? Trace);

/// <summary>
/// The words a capability is made of, and the modules that have no block yet, from
/// <c>docs/governance/CAPABILITIES.yaml</c>. The words are a closed list, so that
/// whoever needs a new one sees first what exists.
/// </summary>
/// <param name="Verbs">What can be done.</param>
/// <param name="Objects">What it can be done with.</param>
/// <param name="WithoutBlock">Module to the capabilities it repeats, as its block would name them.</param>
public sealed record CapabilityVocabulary(
    IReadOnlyList<string> Verbs,
    IReadOnlyDictionary<string, VocabularyObject> Objects,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> WithoutBlock)
{
    // Long enough for any pattern worth keeping, and an end to one that never returns.
    private static readonly TimeSpan MatchLimit = TimeSpan.FromSeconds(5);

    /// <summary>Null when the file is absent. An error leaves out what it is about.</summary>
    public static CapabilityVocabulary? Load(string path, Action<string> error)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        object? raw = null;
        try
        {
            raw = new DeserializerBuilder().WithDuplicateKeyChecking().Build().Deserialize<object?>(File.ReadAllText(path));
        }
        catch (YamlException ex)
        {
            error($"cannot be read -- {ex.InnerException?.Message ?? ex.Message}");
        }

        var shape = new BlockShape(error);
        IReadOnlyDictionary<string, object?> file = raw is null
            ? new Dictionary<string, object?>()
            : shape.Mapping(raw, "the file", "verbs", "objects", "without_block");
        return new CapabilityVocabulary(
            file.TryGetValue("verbs", out object? verbs) ? shape.List(verbs, "verbs") : Array.Empty<string>(),
            file.TryGetValue("objects", out object? objects) ? Read(objects, shape, error) : new Dictionary<string, VocabularyObject>(),
            file.TryGetValue("without_block", out object? without) ? ReadWithoutBlock(without, shape, error) : new Dictionary<string, IReadOnlyDictionary<string, string>>());
    }

    private static IReadOnlyDictionary<string, VocabularyObject> Read(object? raw, BlockShape shape, Action<string> error)
    {
        var objects = new SortedDictionary<string, VocabularyObject>(StringComparer.Ordinal);
        foreach ((string name, object? value) in shape.Mapping(raw, "objects"))
        {
            string where = $"objects.{name}";
            IReadOnlyDictionary<string, object?> entry = shape.Mapping(value, where, "is", "also", "trace");
            if (shape.Line(entry.GetValueOrDefault("is"), where + ".is") is { } meaning)
            {
                objects[name] = new VocabularyObject(
                    meaning,
                    entry.TryGetValue("also", out object? also) ? shape.List(also, where + ".also") : Array.Empty<string>(),
                    entry.TryGetValue("trace", out object? trace) ? ReadTrace(trace, where + ".trace", shape, error) : null);
            }
        }

        return objects;
    }

    private static Trace? ReadTrace(object? raw, string where, BlockShape shape, Action<string> error)
    {
        IReadOnlyDictionary<string, object?> entry = shape.Mapping(raw, where, "pattern", "in");
        string? pattern = shape.Line(entry.GetValueOrDefault("pattern"), where + ".pattern");
        IReadOnlyList<string> kinds = shape.List(entry.GetValueOrDefault("in"), where + ".in");
        if (pattern is null || kinds.Count == 0)
        {
            return null;
        }

        try
        {
            return new Trace(new Regex(pattern, RegexOptions.None, MatchLimit), kinds);
        }
        catch (ArgumentException ex)
        {
            error($"{where}.pattern is no regular expression: {ex.Message}");
            return null;
        }
    }

    // An entry is a module, or a module with what it repeats.
    private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> ReadWithoutBlock(
        object? raw, BlockShape shape, Action<string> error)
    {
        var modules = new SortedDictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        if (raw is not (null or string) and not IEnumerable<object?> || raw is string { Length: > 0 })
        {
            error("without_block is no list");
        }

        foreach (object? entry in raw as IEnumerable<object?> ?? Array.Empty<object?>())
        {
            (string? module, object? repeats) = entry is IDictionary<object, object?> { Count: 1 } one
                ? (one.Keys.First().ToString(), one.Values.First())
                : (shape.Line(entry, "without_block"), null);
            if (module is not null && !modules.TryAdd(module, repeats is null
                    ? new Dictionary<string, string>()
                    : shape.Lines(repeats, $"without_block.{module}", ModuleBlock.CapabilityForm)))
            {
                error($"without_block names {module} twice");
            }
        }

        return modules;
    }
}
