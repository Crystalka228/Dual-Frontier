using System.Text.RegularExpressions;

namespace DualFrontier.Governance;

/// <summary>What of a capability the words of a question met, the strongest first.</summary>
public enum CapabilityMatch
{
    /// <summary>The verb: the question is about this very thing.</summary>
    Verb,

    /// <summary>The object, or another name of it: something is done with it, perhaps not what was asked for.</summary>
    Object,

    /// <summary>A word that stands only in a sentence.</summary>
    Sentence,
}

/// <summary>
/// The words of a question and where they are found. Each word of the question has
/// to begin a word of the text, in any order and case: <c>log</c> begins
/// <c>logs</c> and not <c>topological</c>. The ending of an English verb or
/// plural is no part of it, so <c>unloading a mod</c> finds <c>mod.unload</c>.
/// </summary>
public sealed class CapabilitySearch
{
    private static readonly Regex Word = new(@"\p{Lu}+(?!\p{Ll})|\p{Lu}?\p{Ll}+|\p{L}+|\p{N}+");

    // "logging" is a form of "log"; a short word keeps its last e, or "file" would find "filter"; and what is left
    // has a vowel, or "string" would be a form of "str".
    private static readonly Regex Ending = new(
        @"(?<=(\p{L}))\1(?:ing|ed|ers?)$|(?<=\p{L}{3})(?:(?<=[aeiouy]\p{L}*)ings?|ed|(?<=[sxz]|[cs]h)es|s)$|(?<=\p{L}{4})(?:ers?|ors?|ions?)$|(?<=\p{L}{5})e$");

    // Words of a sentence that say nothing about what is looked for.
    private static readonly HashSet<string> Filler = new(StringComparer.Ordinal)
    {
        "a", "all", "an", "and", "any", "are", "at", "by", "can", "code", "do", "does", "file", "files", "for", "from", "function", "helper", "how", "if",
        "in", "into", "is", "it", "its", "my", "new", "of", "on", "one", "or", "our", "some", "something", "that", "the", "there", "this",
        "to", "we", "what", "when", "where", "which", "who", "with",
    };

    // Each word as it was asked, by what is looked for.
    private readonly Dictionary<string, string> _wanted = new(StringComparer.Ordinal);

    public CapabilitySearch(string question)
    {
        string[] words = WordsOf(question).ToArray();
        string[] telling = words.Where(w => !Filler.Contains(w)).ToArray();
        foreach (string word in telling.Length > 0 ? telling : words)
        {
            _wanted.TryAdd(Ending.Replace(word, string.Empty), word);
        }
    }

    /// <summary>True when the question holds no word at all.</summary>
    public bool IsEmpty => _wanted.Count == 0;

    /// <summary>The words that are looked for, as they were asked.</summary>
    public IReadOnlyCollection<string> Wanted => _wanted.Values;

    /// <summary>What the question met of a capability; null when one of its words stands nowhere.</summary>
    /// <param name="capability">Its name, <c>object.verb</c>.</param>
    /// <param name="otherNames">Other names of the object.</param>
    /// <param name="sentences">What is said of the capability and of the object.</param>
    public CapabilityMatch? Match(string capability, IEnumerable<string> otherNames, IEnumerable<string> sentences)
    {
        string[] verb = WordsOf(capability.Split('.')[1]).ToArray();
        string[] name = WordsOf(capability).Concat(otherNames.SelectMany(WordsOf)).ToArray();
        if (_wanted.Keys.All(w => Begins(w, name)))
        {
            return _wanted.Keys.Any(w => Begins(w, verb)) ? CapabilityMatch.Verb : CapabilityMatch.Object;
        }

        string[] all = name.Concat(sentences.SelectMany(WordsOf)).ToArray();
        return _wanted.Keys.All(w => Begins(w, all)) ? CapabilityMatch.Sentence : null;
    }

    /// <summary>The words of the question that some texts hold.</summary>
    public IReadOnlyList<string> Found(IEnumerable<string> texts)
    {
        string[] words = texts.SelectMany(WordsOf).ToArray();
        return _wanted.Where(w => Begins(w.Key, words)).Select(w => w.Value).ToList();
    }

    /// <summary>
    /// The words of the question that the name of a file holds. A name also shortens a word: <c>Temp</c> stands
    /// for <c>temporary</c>.
    /// </summary>
    public IReadOnlyList<string> FoundInFile(string name)
    {
        string[] words = WordsOf(name).ToArray();
        return _wanted.Where(w => Begins(w.Key, words) || words.Any(n => n.Length >= 4 && w.Value.StartsWith(n, StringComparison.Ordinal)))
            .Select(w => w.Value).ToList();
    }

    /// <summary>True when a name holds every word of the question.</summary>
    public bool IsIn(string name) => !IsEmpty && Found(new[] { name }).Count == _wanted.Count;

    private static bool Begins(string word, IEnumerable<string> words) => words.Any(w => w.StartsWith(word, StringComparison.Ordinal));

    // "ManifestParser.cs", "mod-manifest" and "mod.manifest.json" fall into their words.
    private static IEnumerable<string> WordsOf(string text) => Word.Matches(text).Select(m => m.Value.ToLowerInvariant());
}
