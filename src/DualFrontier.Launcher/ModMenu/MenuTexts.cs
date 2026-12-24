using System;
using System.Collections.Generic;
using System.Globalization;

namespace DualFrontier.Launcher.ModMenu;

/// <summary>
/// The texts of one language. A text of the engine that a player reads comes from here and nowhere else; the text
/// of an exception is not of the engine and is shown as it is.
/// </summary>
internal sealed class MenuTexts
{
    /// <summary>Stands between the forms of a text that goes with a number.</summary>
    internal const char FormSeparator = '|';

    private readonly IReadOnlyDictionary<MenuText, string> _table;

    private MenuTexts(Language language, IReadOnlyDictionary<MenuText, string> table)
    {
        Language = language;
        _table = table;
    }

    public Language Language { get; }

    public string this[MenuText text] => _table[text];

    public static MenuTexts In(Language language) => language == Language.Russian
        ? new MenuTexts(language, RussianTexts.Table)
        : new MenuTexts(language, EnglishTexts.Table);

    /// <summary>The text with its places filled in.</summary>
    public string With(MenuText text, params object?[] values)
        => string.Format(CultureInfo.InvariantCulture, _table[text], values);

    /// <summary>
    /// The form of the text that goes with the number. Place 0 is the number, and the further places are
    /// <paramref name="values"/>.
    /// </summary>
    public string Counted(MenuText text, long number, params string[] values)
    {
        string form = _table[text].Split(FormSeparator)[FormFor(number)];
        var all = new object[values.Length + 1];
        all[0] = number;
        values.CopyTo(all, 1);
        return string.Format(CultureInfo.InvariantCulture, form, all);
    }

    /// <summary>Names in one sentence: "A", "A and B", "A, B and C".</summary>
    public string List(IReadOnlyList<string> names)
    {
        if (names.Count == 0)
            return _table[MenuText.None];
        string last = names[^1];
        if (names.Count == 1)
            return last;

        var before = new string[names.Count - 1];
        for (int i = 0; i < before.Length; i++)
            before[i] = names[i];
        return With(MenuText.And, string.Join(", ", before), last);
    }

    /// <summary>Which form goes with a number: in Russian 1, 21 and 31 share one, 2 to 4 and 22 to 24 another.</summary>
    internal int FormFor(long number)
    {
        if (Language != Language.Russian)
            return number == 1 ? 0 : 1;

        long units = number % 10;
        bool isTeen = number % 100 is >= 11 and <= 14;
        if (units == 1 && !isTeen)
            return 0;
        return units is >= 2 and <= 4 && !isTeen ? 1 : 2;
    }
}
