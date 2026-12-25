using System;
using System.Collections.Generic;

namespace DualFrontier.Application.Modding;

/// <summary>What a start makes of the mods that are switched on.</summary>
internal sealed class StartState
{
    /// <summary>The mods that it brings in, the root mods among them.</summary>
    public ModWish Wish { get; set; } = new();

    /// <summary>The switched-on mods that it goes without.</summary>
    public Dictionary<string, LeftOutMod> LeftOut { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Those of them that replace the same system or close a circle among themselves, though each could start beside the
    /// mods that start: only the player can say which one goes.
    /// </summary>
    public HashSet<string> Undecided { get; } = new(StringComparer.Ordinal);

    /// <summary>Whether manifests were against it on the way, and it did not only lack mods.</summary>
    public bool HadAnError { get; set; }

    /// <summary>All mods on the disk that it has to go without, switched on or not, each with the reason.</summary>
    public Dictionary<string, string> Barred { get; } = new(StringComparer.Ordinal);

    /// <summary>The mods whose record of an error counts no more.</summary>
    public HashSet<string> Again { get; init; } = new(StringComparer.Ordinal);
}
