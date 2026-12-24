using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace DualFrontier.Contracts.Modding;

/// <summary>
/// What a mod says about itself to a player: one text for every language, or a text for each language
/// (MOD_OS_ARCHITECTURE section 2.2, field reference). The length is not limited; a screen cuts what does
/// not fit.
/// </summary>
public sealed class ModDescription
{
    private const string Fallback = "en";

    private static readonly IReadOnlyDictionary<string, string> s_noTexts =
        new ReadOnlyDictionary<string, string>(new Dictionary<string, string>());

    /// <summary>The description of a mod that has none; one shared instance.</summary>
    public static ModDescription None { get; } = new();

    /// <summary>The one text for every language, or null.</summary>
    public string? ForAll { get; init; }

    /// <summary>The texts by language, the keys as written in the manifest.</summary>
    public IReadOnlyDictionary<string, string> ByLanguage { get; init; } = s_noTexts;

    /// <summary>Whether there is no text at all.</summary>
    public bool IsEmpty => ForAll is null && ByLanguage.Count == 0;

    /// <summary>
    /// The text to show in <paramref name="language"/>: the text of that language, without regard to case;
    /// else <see cref="ForAll"/>; else the English one; else that of the first language in ordinal order;
    /// null when there is no text.
    /// </summary>
    public string? In(string language)
    {
        if (TryFind(language, out string? text))
            return text;

        if (ForAll is not null)
            return ForAll;

        if (TryFind(Fallback, out text))
            return text;

        string? first = null;
        foreach (string key in ByLanguage.Keys)
        {
            if (first is null || string.CompareOrdinal(key, first) < 0)
                first = key;
        }

        return first is null ? null : ByLanguage[first];
    }

    private bool TryFind(string language, out string? text)
    {
        foreach (KeyValuePair<string, string> entry in ByLanguage)
        {
            if (string.Equals(entry.Key, language, StringComparison.OrdinalIgnoreCase))
            {
                text = entry.Value;
                return true;
            }
        }

        text = null;
        return false;
    }
}
