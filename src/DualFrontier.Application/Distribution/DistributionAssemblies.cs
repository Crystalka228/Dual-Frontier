using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace DualFrontier.Application.Distribution;

/// <summary>
/// The game assemblies beside the program: where one lies, and which of them a set of mods will ask for and
/// not find. The runtime asks for an assembly when code first needs it, so without this question a missing
/// one shows as a throw in the middle of a mod.
/// </summary>
internal static class DistributionAssemblies
{
    /// <summary>
    /// The file a requested assembly would be loaded from, or <see langword="null"/> when the distribution
    /// does not carry it. Versions are not matched: the distribution root is built as one.
    /// </summary>
    internal static string? PathFor(string distributionRoot, string? simpleName)
    {
        if (string.IsNullOrEmpty(simpleName)) return null;

        // A name with a separator could reach outside the distribution root.
        if (simpleName.Contains(Path.DirectorySeparatorChar) ||
            simpleName.Contains(Path.AltDirectorySeparatorChar))
        {
            return null;
        }

        string candidate = Path.Combine(distributionRoot, simpleName + ".dll");
        return File.Exists(candidate) ? candidate : null;
    }

    /// <summary>
    /// The assemblies the mods will not find, each once and with the assembly that needs it. An assembly of
    /// the distribution is followed to what it needs itself; one that the host gave the runtime at its start,
    /// the framework above all, is not.
    ///
    /// <para>
    /// Only metadata is read. Nothing is loaded into a context, no code runs and no file stays open.
    /// A mod file that is missing or is no assembly is passed over: the pipeline refuses it by name.
    /// </para>
    /// </summary>
    /// <param name="distributionRoot">The directory the probe of the host looks in.</param>
    /// <param name="regularMods">The assembly files of the regular mods.</param>
    /// <param name="sharedMods">The assembly files of the shared mods, which other mods may reference.</param>
    internal static IReadOnlyList<string> FindMissing(
        string distributionRoot, IReadOnlyList<string> regularMods, IReadOnlyList<string> sharedMods)
    {
        var missing = new List<string>();

        // Without the list nobody can say what is missing, and a wrong refusal is worse than a late one.
        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is not string platform)
            return missing;

        var given = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in platform.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            given.Add(Path.GetFileNameWithoutExtension(file));

        var shared = new HashSet<string>(StringComparer.Ordinal);
        var toRead = new Queue<(References Of, bool IsMod)>();
        foreach (string file in sharedMods)
        {
            if (TryRead(file, out References? references))
            {
                shared.Add(references.Name);
                toRead.Enqueue((references, IsMod: true));
            }
            else
            {
                // It has a place of its own and does not belong into the distribution root.
                shared.Add(Path.GetFileNameWithoutExtension(file));
            }
        }
        foreach (string file in regularMods)
        {
            if (TryRead(file, out References? references))
                toRead.Enqueue((references, IsMod: true));
        }

        var asked = new HashSet<string>(StringComparer.Ordinal);
        while (toRead.TryDequeue(out (References Of, bool IsMod) next))
        {
            foreach (string name in next.Of.Names)
            {
                // The contexts of mods answer for shared mods; the default context, where an assembly of
                // the distribution lives, does not.
                if ((next.IsMod && shared.Contains(name)) || given.Contains(name) || !asked.Add(name))
                    continue;

                string? path = PathFor(distributionRoot, name);
                if (path is not null && TryRead(path, out References? references))
                    toRead.Enqueue((references, IsMod: false));
                else
                    missing.Add($"{name}.dll (needed by {next.Of.Name})");
            }
        }
        return missing;
    }

    private static bool TryRead(string file, [NotNullWhen(true)] out References? references)
    {
        references = null;
        try
        {
            using var stream = new FileStream(
                file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var image = new PEReader(stream);
            if (!image.HasMetadata || !IsWhole(image.PEHeaders, stream.Length)) return false;

            MetadataReader metadata = image.GetMetadataReader();
            if (!metadata.IsAssembly) return false;

            var names = new List<string>(metadata.AssemblyReferences.Count);
            foreach (AssemblyReferenceHandle handle in metadata.AssemblyReferences)
                names.Add(metadata.GetString(metadata.GetAssemblyReference(handle).Name));
            references = new References(metadata.GetString(metadata.GetAssemblyDefinition().Name), names);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            return false;
        }
    }

    // The metadata can be whole in a file that lost its end, and the runtime refuses such a file only when it
    // loads it.
    private static bool IsWhole(PEHeaders headers, long length)
    {
        foreach (SectionHeader section in headers.SectionHeaders)
        {
            if ((long)section.PointerToRawData + section.SizeOfRawData > length) return false;
        }
        return true;
    }

    private sealed record References(string Name, IReadOnlyList<string> Names);
}
