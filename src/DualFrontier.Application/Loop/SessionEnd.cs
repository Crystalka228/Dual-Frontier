using System;
using System.Collections.Generic;
using DualFrontier.Application.Modding;

namespace DualFrontier.Application.Loop;

/// <summary>What the end of a session has to tell, for whoever starts the next one.</summary>
/// <param name="DroppedEvents">The queued events that no handler got any more.</param>
/// <param name="UnloadedMods">The regular mods that were active until the end.</param>
/// <param name="Warnings">What went wrong while the mods left; it stands in the log too.</param>
/// <param name="ModsThatKeptTheirMemory">
/// The ids of the mods whose memory did not come back, each once. Something still refers to them, and until the process
/// ends it goes on doing so.
/// </param>
internal sealed record SessionEnd(
    int DroppedEvents,
    int UnloadedMods,
    IReadOnlyList<ValidationWarning> Warnings,
    IReadOnlyList<string> ModsThatKeptTheirMemory)
{
    /// <summary>The end of a session that has not come as far as its mods.</summary>
    public static readonly SessionEnd Nothing =
        new(DroppedEvents: 0, UnloadedMods: 0, Array.Empty<ValidationWarning>(), Array.Empty<string>());
}
