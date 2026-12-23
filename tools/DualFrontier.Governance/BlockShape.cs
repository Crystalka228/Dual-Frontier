using System.Text.RegularExpressions;

namespace DualFrontier.Governance;

/// <summary>
/// Reads hand-written YAML against the shape it should have. Everything that does
/// not fit is told to <paramref name="error"/> and left out: a key nobody reads
/// would otherwise look like a statement that counts.
/// </summary>
internal sealed class BlockShape(Action<string> error)
{
    /// <summary>The entries of a mapping; none, with an error, when the value is something else or empty.</summary>
    public IReadOnlyDictionary<string, object?> Mapping(object? raw, string where)
    {
        if (raw is IDictionary<object, object?> { Count: > 0 } mapping)
        {
            return mapping.ToDictionary(e => e.Key.ToString() ?? string.Empty, e => e.Value, StringComparer.Ordinal);
        }

        error($"{where} is no mapping with entries");
        return new Dictionary<string, object?>();
    }

    /// <summary>The entries of a mapping whose keys are all known.</summary>
    public IReadOnlyDictionary<string, object?> Mapping(object? raw, string where, params string[] known)
    {
        IReadOnlyDictionary<string, object?> mapping = Mapping(raw, where);
        foreach (string key in mapping.Keys.Except(known))
        {
            error($"{where} has the unknown key '{key}' (known: {string.Join(", ", known)}; nearest: {Words.Nearest(key, known, 1)[0]})");
        }

        return mapping;
    }

    /// <summary>A mapping from names of the given form to one line of text each.</summary>
    public IReadOnlyDictionary<string, string> Lines(object? raw, string where, Regex form)
    {
        var lines = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach ((string name, object? value) in Mapping(raw, where))
        {
            if (!form.IsMatch(name))
            {
                error($"{where}: '{name}' is not of the form {form}");
            }
            else if (Line(value, $"{where}.{name}") is { } line)
            {
                lines[name] = line;
            }
        }

        return lines;
    }

    /// <summary>One line of text, or null with an error.</summary>
    public string? Line(object? raw, string where)
    {
        if (raw is string text && text.Trim() is { Length: > 0 } line && !line.Contains('\n'))
        {
            return line;
        }

        error($"{where} needs one line of text");
        return null;
    }

    /// <summary>A list of texts.</summary>
    public IReadOnlyList<string> List(object? raw, string where)
    {
        if (raw is IEnumerable<object?> list and not IDictionary<object, object?> && list.Any())
        {
            return list.Select(entry => Line(entry, where)).OfType<string>().ToList();
        }

        error($"{where} is no list with entries");
        return Array.Empty<string>();
    }
}
