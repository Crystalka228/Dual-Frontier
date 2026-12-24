using System;
using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;

namespace DualFrontier.Application.Modding;

/// <summary>
/// The assembly of a mod as it lay on the disk, read once. The runtime gets the bytes and never the path: a file it is
/// given by path stays mapped while anything of the mod lives, a new version copied over it ends the process, and one
/// that replaces it is not seen. So a player or an author may change the files of a mod at any time.
///
/// <para>
/// An assembly loaded in this way has an empty <see cref="Assembly.Location"/>. Whoever needs the place asks for
/// <see cref="Path"/>.
/// </para>
/// </summary>
internal sealed class ModAssemblyFile
{
    private ModAssemblyFile(string path, byte[] image)
    {
        Path = path;
        Image = image;
    }

    /// <summary>The full path of the file.</summary>
    public string Path { get; }

    /// <summary>What the file held.</summary>
    public byte[] Image { get; }

    /// <summary>Reads the file and closes it.</summary>
    public static ModAssemblyFile Read(string path)
        => new(System.IO.Path.GetFullPath(path), File.ReadAllBytes(path));

    /// <summary>The simple name of the assembly; null when the file holds none.</summary>
    /// <exception cref="BadImageFormatException">The file is damaged or no assembly at all.</exception>
    public string? ReadSimpleName()
    {
        try
        {
            using var image = new PEReader(new MemoryStream(Image));
            if (!image.HasMetadata)
                return null;
            MetadataReader metadata = image.GetMetadataReader();
            return metadata.IsAssembly ? metadata.GetString(metadata.GetAssemblyDefinition().Name) : null;
        }
        catch (BadImageFormatException ex)
        {
            throw NoAssembly(ex);
        }
    }

    /// <summary>Loads the assembly, with its symbols when they lie beside it, so that a stack trace has the lines.</summary>
    /// <exception cref="BadImageFormatException">The file is damaged or no assembly at all.</exception>
    public Assembly LoadInto(AssemblyLoadContext context)
    {
        byte[]? symbols = ReadSymbols();
        try
        {
            return context.LoadFromStream(
                new MemoryStream(Image), symbols is null ? null : new MemoryStream(symbols));
        }
        catch (BadImageFormatException ex)
        {
            throw NoAssembly(ex);
        }
    }

    // Whoever reads bytes cannot say where they are from.
    private BadImageFormatException NoAssembly(BadImageFormatException cause)
        => new($"The file '{Path}' is no whole assembly", Path, cause);

    // The runtime takes any symbols from memory without a question. Those of another build would give wrong lines, and
    // a build that is copied over a mod puts one file in place before the other.
    private byte[]? ReadSymbols()
    {
        string path = System.IO.Path.ChangeExtension(Path, ".pdb");
        try
        {
            if (!File.Exists(path))
                return null;
            byte[] symbols = File.ReadAllBytes(path);
            using MetadataReaderProvider provider = MetadataReaderProvider.FromPortablePdbStream(new MemoryStream(symbols));
            return provider.GetMetadataReader().DebugMetadataHeader is { } header && IsOfThisBuild(new BlobContentId(header.Id))
                ? symbols
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            // They only make a stack trace better.
            return null;
        }
    }

    private bool IsOfThisBuild(BlobContentId symbols)
    {
        using var image = new PEReader(new MemoryStream(Image));
        foreach (DebugDirectoryEntry entry in image.ReadDebugDirectory())
        {
            if (entry.Type == DebugDirectoryEntryType.CodeView
                && new BlobContentId(image.ReadCodeViewDebugDirectoryData(entry).Guid, entry.Stamp) == symbols)
                return true;
        }
        return false;
    }
}
