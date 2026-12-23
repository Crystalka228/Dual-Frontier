using DualFrontier.Core.Interop;

namespace DualFrontier.Runtime.Assets;

/// <summary>
/// The files under the asset root. A path that leads out of the root is refused, and a decoded picture is
/// kept until <see cref="ClearCache"/> or the disposal, so equal paths give the same instance.
/// </summary>
public sealed class AssetManager : IDisposable
{
    private readonly string _rootDirectory;
    private readonly Dictionary<AssetPath, PngImage> _pngCache = new();
    private bool _disposed;

    /// <summary>The absolute asset root, with a separator at its end.</summary>
    public string RootDirectory => _rootDirectory;

    /// <param name="rootDirectory">
    /// An absolute path is taken as it is. A relative one is looked for from the directory of the program
    /// upwards, and the first that holds <c>shaders/</c> counts: without that mark any directory of the same
    /// name on the way would do.
    /// </param>
    /// <exception cref="CannotStartException">There is no such directory.</exception>
    public AssetManager(string rootDirectory)
    {
        ArgumentNullException.ThrowIfNull(rootDirectory);
        string resolved = Locate(rootDirectory);

        // ResolvePath compares by prefix, so without the separator "assets-old" would lie in "assets".
        _rootDirectory = Path.GetFullPath(resolved);
        if (!_rootDirectory.EndsWith(Path.DirectorySeparatorChar))
        {
            _rootDirectory += Path.DirectorySeparatorChar;
        }
    }

    /// <param name="rootDirectory">The root as it was given.</param>
    /// <param name="from">Where to begin instead of the directory of the program.</param>
    internal static string Locate(string rootDirectory, string? from = null)
    {
        if (Path.IsPathRooted(rootDirectory))
        {
            return Directory.Exists(rootDirectory)
                ? rootDirectory
                : throw Missing(rootDirectory, new[] { rootDirectory });
        }

        string marker = Path.Combine(rootDirectory, "shaders");
        string? directory = ProgramDirectory.FindUpwards(
            marker, Directory.Exists, out IReadOnlyList<string> places, from);
        return directory is not null ? Path.Combine(directory, rootDirectory) : throw Missing(marker, places);
    }

    private static CannotStartException Missing(string directory, IReadOnlyList<string> places)
        => new(
            $"the game is incomplete: its folder '{directory}' is missing (looked for {string.Join(", ", places)})",
            CannotStartException.UnpackAgain);

    public PngImage LoadPng(AssetPath path)
    {
        ThrowIfDisposed();
        if (_pngCache.TryGetValue(path, out PngImage? cached))
        {
            return cached;
        }

        string fullPath = ResolvePath(path);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException(
                $"Asset not found: {path.RelativePath} (resolved: {fullPath})", fullPath);
        }

        PngImage image = PngDecoder.DecodeFile(fullPath);
        _pngCache[path] = image;
        return image;
    }

    /// <summary>The absolute path of an asset.</summary>
    /// <exception cref="InvalidOperationException">The path leads out of the root.</exception>
    public string ResolvePath(AssetPath path)
    {
        ThrowIfDisposed();
        string combined = Path.GetFullPath(Path.Combine(_rootDirectory, path.RelativePath));

        // The comparison follows the file system. Where case matters, a path that differs from the root only
        // in case is another directory, and a comparison that ignores case would let it out.
        StringComparison pathComparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        if (!combined.StartsWith(_rootDirectory, pathComparison))
        {
            throw new InvalidOperationException(
                $"Asset path escapes root directory: {path.RelativePath}");
        }
        return combined;
    }

    public void ClearCache()
    {
        ThrowIfDisposed();
        _pngCache.Clear();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _pngCache.Clear();
        _disposed = true;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(AssetManager));
        }
    }
}
