using System;
using System.Collections.Generic;
using DualFrontier.Contracts.Modding;

namespace DualFrontier.Application.Modding;

/// <summary>
/// A regular mod as <see cref="ModLoader.LoadRegularMod"/> loaded it, before anything of it is registered.
/// A shared mod, which has no entry point, is a <see cref="LoadedSharedMod"/>.
/// </summary>
/// <param name="ModId">Unique identifier taken from <see cref="ModManifest.Id"/>.</param>
/// <param name="Manifest">Parsed manifest metadata.</param>
/// <param name="Instance"><c>IMod</c> instance ready for <c>Initialize</c>.</param>
/// <param name="Context">Assembly load context owning the mod's assemblies.</param>
/// <param name="DeclaredSystemTypes">
/// Every type of the mod that can be registered as a system (<see cref="ModLoader.IsSystemType"/>).
/// <see cref="ContractValidator"/> finds write conflicts from them before the code of the mod runs.
/// </param>
internal sealed record LoadedMod(
    string ModId,
    ModManifest Manifest,
    IMod Instance,
    ModLoadContext Context,
    IReadOnlyList<Type> DeclaredSystemTypes)
{
    /// <summary>
    /// The types of the mod that did not load, with the reasons, as text for its author; null when all did.
    /// Only a mod with an absent optional dependency is loaded without them.
    /// </summary>
    public string? LeftOutTypes { get; init; }

    /// <summary>
    /// The API issued to the mod; null until the pipeline initializes it. It is kept because the unload chain
    /// ends the subscriptions through it (MOD_OS_ARCHITECTURE section 9.4, the unload chain). It is not a
    /// parameter of the record, because it does not exist yet when the mod is loaded.
    /// </summary>
    public RestrictedModApi? Api { get; internal set; }

    /// <summary>
    /// Which load of the mod this is. The loader numbers every load from 1 and gives no number twice, so it tells
    /// two versions under one id apart. 0 until the loader has the mod.
    /// </summary>
    public int Load { get; internal set; }

    /// <summary>What this load has registered; null until the pipeline opens it.</summary>
    public ModSubScheduler? Unit { get; internal set; }

    /// <summary>The files the mod was loaded from; null for a mod that was built in memory.</summary>
    public ModFileStamp? Files { get; init; }
}
