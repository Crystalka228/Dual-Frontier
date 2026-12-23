using System.IO;
using DualFrontier.DevBridge.Client;

namespace DualFrontier.DevBridge.Mcp;

/// <summary>The one directory that reference pictures are read from and written to.</summary>
internal sealed class References
{
    private readonly string _directory;

    public References(string directory) => _directory = Path.GetFullPath(directory);

    /// <summary>
    /// The file of a reference: a plain file name, <c>.png</c> added when it has no extension. Neither it nor
    /// the file written beside it may be a link, which would lead out of the directory.
    /// </summary>
    /// <exception cref="UsageException">The name leaves the directory or names no PNG.</exception>
    public string PathOf(string name)
    {
        string file = Path.HasExtension(name) ? name : name + ".png";
        if (file != Path.GetFileName(file) || file.StartsWith('.') || file.Contains('\\') || file.Contains('\0')
            || !file.EndsWith(".png", System.StringComparison.OrdinalIgnoreCase))
        {
            throw new UsageException(
                $"a reference is the name of a PNG file that stays in the references directory {_directory}, not \"{name}\"");
        }

        string path = Path.Combine(_directory, file);
        if (new FileInfo(path).LinkTarget is not null || new FileInfo(path + ".partial").LinkTarget is not null)
        {
            throw new UsageException($"{path} is a link and may lead out of the references directory");
        }

        return path;
    }

    /// <summary>A directory that exists keeps its mode: it may be one of the repository.</summary>
    public void Create() => Directory.CreateDirectory(_directory);
}
