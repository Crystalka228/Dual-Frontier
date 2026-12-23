namespace DualFrontier.Governance;

/// <summary>Closeness of written words: what a mistyped one was probably meant to be.</summary>
public static class Words
{
    /// <summary>The number of single-letter insertions, removals and replacements between two words, case aside.</summary>
    public static int Distance(string a, string b)
    {
        a = a.ToLowerInvariant();
        b = b.ToLowerInvariant();
        int[] row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            int diagonal = row[0];
            row[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int replaced = diagonal + (a[i - 1] == b[j - 1] ? 0 : 1);
                diagonal = row[j];
                row[j] = Math.Min(replaced, Math.Min(row[j], row[j - 1]) + 1);
            }
        }

        return row[b.Length];
    }

    /// <summary>The known words closest to <paramref name="word"/>, the closest first.</summary>
    public static IReadOnlyList<string> Nearest(string word, IEnumerable<string> known, int count) =>
        known.Distinct(StringComparer.Ordinal)
            .OrderBy(k => (double)Distance(word, k) / Math.Max(word.Length, k.Length))
            .ThenBy(k => k, StringComparer.Ordinal)
            .Take(count)
            .ToList();
}
