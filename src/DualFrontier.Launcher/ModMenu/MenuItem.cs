using System;
using DualFrontier.Application.Modding;

namespace DualFrontier.Launcher.ModMenu;

/// <summary>One row of the list: a mod, or a folder that holds none the game can load.</summary>
internal sealed class MenuItem
{
    /// <summary>What the row is known by when the list is made anew.</summary>
    public required string Key { get; init; }

    public required string Name { get; init; }

    /// <summary>The line below the name.</summary>
    public required string Id { get; init; }

    public string Version { get; init; } = "";

    public required string State { get; init; }

    public Tone StateTone { get; init; }

    /// <summary>
    /// What the commit will do with the mod, in a word, or, when nothing, that the disk holds another version of it;
    /// null when neither.
    /// </summary>
    public string? Tag { get; init; }

    public Tone TagTone { get; init; }

    /// <summary>The mod; null for a folder without one.</summary>
    public EditableModInfo? Mod { get; init; }

    /// <summary>What is wrong with the folder; null for a mod.</summary>
    public ModDiscoveryProblem? Problem { get; init; }

    /// <summary>Whether the distribution names it.</summary>
    public bool IsPartOfTheGame => Mod is { IsRoot: true };

    /// <summary>
    /// Why the last commit, which was to bring the mod in, was refused; null when it was not, or for another mod of it.
    /// The error can name a mod that this one needs.
    /// </summary>
    public ValidationError? Refusal { get; init; }

    public bool IsRefused => Refusal is not null;

    /// <summary>Whether what was refused is its restart: it runs and is well, and keeps the mark for the next try.</summary>
    public bool IsRefusedRestart => IsRefused && Mod is { Reload: not null, Change: ModChange.Reload };

    /// <summary>Whether R takes the mark of a restart away. It does not while a chosen mod counts on the new version.</summary>
    public bool CanStayAsItRuns => Mod is { Change: ModChange.Reload, Reload.IsPossible: true };

    /// <summary>Whether it is loaded and at fault.</summary>
    public bool IsBroken => Mod is { IsCurrentlyActive: true, Fault.IsCounted: true };

    /// <summary>Where the handle of the switch is: 0 off, 1 on.</summary>
    public Transition Handle;

    public static int ByName(MenuItem one, MenuItem other)
    {
        int byName = string.Compare(one.Name, other.Name, StringComparison.OrdinalIgnoreCase);
        return byName != 0 ? byName : string.CompareOrdinal(one.Key, other.Key);
    }
}
