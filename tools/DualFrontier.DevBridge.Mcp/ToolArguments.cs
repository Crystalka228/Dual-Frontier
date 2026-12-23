using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using DualFrontier.DevBridge.Client;

namespace DualFrontier.DevBridge.Mcp;

/// <summary>
/// The arguments of one call, checked as they are read; a wrong one is a <see cref="UsageException"/> with a
/// sentence for the caller.
/// </summary>
internal sealed class ToolArguments
{
    private readonly IDictionary<string, JsonElement> _values;

    public ToolArguments(IDictionary<string, JsonElement>? values, IReadOnlyCollection<string> allowed)
    {
        _values = values ?? new Dictionary<string, JsonElement>();
        string? unknown = _values.Keys.FirstOrDefault(k => !allowed.Contains(k));
        if (unknown is not null)
        {
            throw new UsageException(
                $"there is no parameter `{unknown}`; " +
                (allowed.Count == 0 ? "the tool takes none" : $"the tool takes {string.Join(", ", allowed)}"));
        }
    }

    public string? Text(string name)
    {
        if (!TryGet(name, out JsonElement value))
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text
            ? text
            : throw new UsageException($"`{name}` is a text that is not empty, not {value.GetRawText()}");
    }

    public string RequiredText(string name) => Text(name) ?? throw Needed(name);

    public bool? Flag(string name)
    {
        if (!TryGet(name, out JsonElement value))
        {
            return null;
        }

        return value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : throw new UsageException($"`{name}` is true or false, not {value.GetRawText()}");
    }

    public bool RequiredFlag(string name) => Flag(name) ?? throw Needed(name);

    public int? Whole(string name, int minimum, int maximum = int.MaxValue)
    {
        if (!TryGet(name, out JsonElement value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number)
            && number >= minimum && number <= maximum)
        {
            return number;
        }

        string range = maximum == int.MaxValue ? $"{minimum} or more" : $"from {minimum} to {maximum}";
        throw new UsageException(
            $"`{name}` is a whole number {(maximum == int.MaxValue ? "of " : "")}{range}, not {value.GetRawText()}");
    }

    public int RequiredWhole(string name, int minimum, int maximum) => Whole(name, minimum, maximum) ?? throw Needed(name);

    public float? Real(string name)
    {
        if (!TryGet(name, out JsonElement value))
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.Number && value.TryGetSingle(out float number) && float.IsFinite(number)
            ? number
            : throw new UsageException($"`{name}` is a number, not {value.GetRawText()}");
    }

    private static UsageException Needed(string name) => new($"`{name}` is needed");

    // A null argument is one that was left out.
    private bool TryGet(string name, out JsonElement value)
        => _values.TryGetValue(name, out value) && value.ValueKind != JsonValueKind.Null;
}
