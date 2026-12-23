using System;
using System.Collections.Generic;
using System.IO;
using DualFrontier.Core.Modding;

namespace DualFrontier.Application.Modding;

/// <summary>
/// Finds the mods in the subdirectories of one directory. A subdirectory without a
/// <c>mod.manifest.json</c> is no mod and is passed over. One whose manifest cannot be read becomes a
/// problem of the result, and the others are found all the same.
/// </summary>
public sealed class DefaultModDiscoverer : IModDiscoverer
{
    private readonly string _rootPath;

    /// <param name="rootPath">
    /// The directory that holds the mods. It may be absent: a game without mods has none.
    /// </param>
    public DefaultModDiscoverer(string rootPath)
    {
        _rootPath = rootPath ?? throw new ArgumentNullException(nameof(rootPath));
    }

    /// <inheritdoc />
    public ModDiscovery Discover()
    {
        var found = new List<DiscoveredModInfo>();
        var unreadable = new List<ModDiscoveryProblem>();
        if (!Directory.Exists(_rootPath))
            return ModDiscovery.Of(found);

        foreach (string directory in Directory.EnumerateDirectories(_rootPath))
        {
            if (!File.Exists(Path.Combine(directory, "mod.manifest.json")))
                continue;
            try
            {
                found.Add(new DiscoveredModInfo(directory, ModLoader.ReadManifestFromDirectory(directory)));
            }
            catch (Exception ex)
            {
                unreadable.Add(ModDiscoveryProblem.OfUnreadableManifest(directory, ExceptionText.Describe(ex)));
            }
        }
        return ModDiscovery.Of(found, unreadable);
    }
}
