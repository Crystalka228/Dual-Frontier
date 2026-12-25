using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace DualFrontier.Application.Settings;

/// <summary>
/// What the player has set, as it is in memory. A value is replaced as a whole with <c>with</c> and handed to the
/// store, so the lists are not changed in place: the store tells what changed by comparing the two.
/// </summary>
internal sealed record PlayerSettings
{
    /// <summary>"ru" or "en"; null is the language of the computer.</summary>
    public string? Language { get; init; }

    public bool Transitions { get; init; } = true;

    public bool LiveBackground { get; init; } = true;

    /// <summary>
    /// The optional mods the player switched on himself. A mod that is in only because another one needs it is not
    /// listed: it is found again at each start.
    /// </summary>
    public IReadOnlyList<string> ChosenMods { get; init; } = [];

    /// <summary>The mods that are not started although they are chosen, by id, with the reason.</summary>
    public IReadOnlyDictionary<string, ModOffRecord> ModsOff { get; init; } =
        ReadOnlyDictionary<string, ModOffRecord>.Empty;
}
