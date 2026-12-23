namespace DualFrontier.Governance;

/// <summary>The texts of a root's files, each read once in a run.</summary>
public sealed class SourceText
{
    private readonly string _root;
    private readonly Dictionary<string, string> _texts = new(StringComparer.Ordinal);

    public SourceText(string root) => _root = root;

    public string Read(string path)
    {
        if (!_texts.TryGetValue(path, out string? text))
        {
            _texts[path] = text = File.ReadAllText(Path.Combine(_root, path.Replace('/', Path.DirectorySeparatorChar)));
        }

        return text;
    }
}
