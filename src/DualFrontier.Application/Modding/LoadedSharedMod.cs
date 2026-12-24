using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Loader;
using DualFrontier.Contracts.Modding;

namespace DualFrontier.Application.Modding;

/// <summary>
/// A shared mod as <see cref="ModLoader.LoadSharedMod"/> loaded it (MOD_OS_ARCHITECTURE section 1.2, load graph
/// invariants). It has no entry point: it only gives types to other mods. A regular mod, which has one, is a
/// <see cref="LoadedMod"/>.
/// </summary>
/// <param name="ModId">Unique identifier from <see cref="ModManifest.Id"/>.</param>
/// <param name="Manifest">Parsed manifest metadata; its kind is <see cref="ModKind.Shared"/>.</param>
/// <param name="Context">The one shared context of the session, the same for every shared mod.</param>
/// <param name="Assembly">The loaded assembly.</param>
/// <param name="ExportedTypes">
/// The public types of the assembly. All of them load, or the mod is refused.
/// </param>
internal sealed record LoadedSharedMod(
    string ModId,
    ModManifest Manifest,
    AssemblyLoadContext Context,
    Assembly Assembly,
    IReadOnlyList<Type> ExportedTypes)
{
    /// <summary>The full path of the file the assembly was read from. The assembly itself does not know it.</summary>
    public string AssemblyPath { get; init; } = string.Empty;

    /// <summary>The files the mod was loaded from; null for a mod that was built in memory.</summary>
    public ModFileStamp? Files { get; init; }
}
