using System.Text.RegularExpressions;

namespace DualFrontier.Governance;

/// <summary>State that exists once in a process, and the rule every caller keeps (FRAMEWORK 14.3).</summary>
public sealed record HeldState(string Rule, string State);

/// <summary>
/// The <c>module</c> block of a module document's frontmatter (FRAMEWORK 14.3): what
/// a module says of itself because no program can read it out of the code.
/// </summary>
/// <param name="Can">Capability to one line that says what it does here.</param>
/// <param name="Provides">Contract to the place of its version, or <see cref="NoVersion"/>.</param>
/// <param name="Mirrors">Contract of another module to the place of the copy of its version, or <see cref="NoVersion"/>.</param>
/// <param name="Repeats">Capability of another module that is written again here, to the reason.</param>
/// <param name="Covers">Projects without a document of their own that this document speaks for.</param>
/// <param name="Holds">Name of a process-wide state to its rule.</param>
/// <param name="Uses">Contract or module that is used in a way the code does not show, to how.</param>
public sealed record ModuleBlock(
    IReadOnlyDictionary<string, string> Can,
    IReadOnlyDictionary<string, string> Provides,
    IReadOnlyDictionary<string, string> Mirrors,
    IReadOnlyDictionary<string, string> Repeats,
    IReadOnlyList<string> Covers,
    IReadOnlyDictionary<string, HeldState> Holds,
    IReadOnlyDictionary<string, string> Uses)
{
    public const string Key = "module";

    /// <summary>Written where a contract has no version, so that a missing one is seen.</summary>
    public const string NoVersion = "none";

    /// <summary>
    /// The rules of a held state: one caller after the other; a second caller at the same time is refused;
    /// only the main thread; only while no tick runs.
    /// </summary>
    public static readonly IReadOnlyList<string> Rules = new[] { "serial", "one-caller", "main-thread", "between-ticks" };

    /// <summary>A capability: <c>object.verb</c>.</summary>
    public static readonly Regex CapabilityForm = new(@"^[a-z][a-z0-9-]*\.[a-z][a-z0-9-]*$");

    /// <summary>The name of a contract, a state or a word of the vocabulary.</summary>
    public static readonly Regex NameForm = new(@"^[a-z][a-z0-9-]*$");

    private static readonly Regex Anything = new(".");
    private static readonly IReadOnlyDictionary<string, string> Nothing = new Dictionary<string, string>();

    public static ModuleBlock Parse(object? raw, Action<string> error)
    {
        var shape = new BlockShape(error);
        IReadOnlyDictionary<string, object?> block = shape.Mapping(
            raw, Key, "can", "provides", "mirrors", "repeats", "covers", "holds", "uses");
        IReadOnlyDictionary<string, string> Lines(string key, Regex form) =>
            block.TryGetValue(key, out object? value) ? shape.Lines(value, $"{Key}.{key}", form) : Nothing;

        if (!block.ContainsKey("can"))
        {
            error($"{Key} says nothing the module can do ('can' is missing)");
        }

        var holds = new SortedDictionary<string, HeldState>(StringComparer.Ordinal);
        foreach ((string name, object? value) in block.TryGetValue("holds", out object? held)
                     ? shape.Mapping(held, $"{Key}.holds")
                     : new Dictionary<string, object?>())
        {
            string where = $"{Key}.holds.{name}";
            IReadOnlyDictionary<string, object?> entry = shape.Mapping(value, where, "rule", "state");
            string? rule = shape.Line(entry.GetValueOrDefault("rule"), where + ".rule");
            string? state = shape.Line(entry.GetValueOrDefault("state"), where + ".state");
            if (!NameForm.IsMatch(name))
            {
                error($"{Key}.holds: '{name}' is not of the form {NameForm}");
            }
            else if (rule is not null && !Rules.Contains(rule))
            {
                error($"{where}.rule '{rule}' is none of {string.Join(", ", Rules)}");
            }
            else if (rule is not null && state is not null)
            {
                holds[name] = new HeldState(rule, state);
            }
        }

        return new ModuleBlock(
            Lines("can", CapabilityForm),
            Lines("provides", NameForm),
            Lines("mirrors", NameForm),
            Lines("repeats", CapabilityForm),
            block.TryGetValue("covers", out object? covers) ? shape.List(covers, $"{Key}.covers") : Array.Empty<string>(),
            holds,
            Lines("uses", Anything));
    }
}
