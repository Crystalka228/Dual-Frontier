using System;

namespace DualFrontier.Application.Modding;

/// <summary>What a change of the mod set does in one of its steps.</summary>
internal enum ModChangeStage
{
    /// <summary>
    /// A mod is taken out: its registrations, its systems, its code. When other mods come in with the same change,
    /// or another version of this one, that is behind all of their steps, but for a mod at fault.
    /// </summary>
    Unloading,

    /// <summary>
    /// A mod is out, and the collector has not released its memory yet. After a limit the change goes on without
    /// it and says so in a warning.
    /// </summary>
    WaitingForMemory,

    /// <summary>The assembly of a mod is loaded, beside the version that runs when there is one.</summary>
    Loading,

    /// <summary>The mods that come in are checked against each other and against the active ones.</summary>
    Checking,

    /// <summary>A mod registers what it brings.</summary>
    Starting,

    /// <summary>The systems of all mods are put in order, and the new ones are initialized.</summary>
    Scheduling,

    /// <summary>A mod writes its part of the world.</summary>
    Seeding,
}

/// <summary>
/// One step of a change of the mod set, named before it is done, so that a screen can show it meanwhile.
/// </summary>
/// <param name="Stage">What is done.</param>
/// <param name="ModId">The mod it is done for; null when it is done for all.</param>
/// <param name="Pause">
/// The time that must pass before the step is done. The collector and the finalizers work in it.
/// </param>
internal readonly record struct ModChangeStep(ModChangeStage Stage, string? ModId, TimeSpan Pause = default);
