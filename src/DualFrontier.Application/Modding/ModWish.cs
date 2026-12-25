using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace DualFrontier.Application.Modding;

/// <summary>The choice of mods itself, apart from what is loaded, so that a change can be tried on a copy.</summary>
internal sealed class ModWish
{
    /// <summary>An empty choice over what runs.</summary>
    public ModWish()
    {
    }

    /// <summary>An empty choice for a start that is being worked out. Both are read as they are at each time.</summary>
    public ModWish(IReadOnlyDictionary<string, string> barred, IReadOnlySet<string> foreseen)
    {
        Barred = barred;
        Foreseen = foreseen;
    }

    /// <summary>The regular and shared mods that shall be active after the commit, without the shared ones that are.</summary>
    public HashSet<string> Chosen { get; private set; } = new(StringComparer.Ordinal);

    /// <summary>Those of them that run and shall be loaded anew.</summary>
    public HashSet<string> Reload { get; private set; } = new(StringComparer.Ordinal);

    /// <summary>Those to be loaded anew for their own sake; the rest of them came with one of these.</summary>
    public HashSet<string> Marked { get; private set; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Those of the marked ones that the player has not marked: the version that runs lacks what it needs.
    /// </summary>
    public HashSet<string> Stranded { get; private set; } = new(StringComparer.Ordinal);

    /// <summary>Those that are chosen only because another one needs them.</summary>
    public HashSet<string> CameAlong { get; private set; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The mods that the start has to go without, each with the reason. Copies share them. None in a choice over what runs.
    /// </summary>
    public IReadOnlyDictionary<string, string> Barred { get; private set; } = ReadOnlyDictionary<string, string>.Empty;

    /// <summary>
    /// The mods that will be in for sure, while the start is worked out: nobody else has to give what they give.
    /// </summary>
    public IReadOnlySet<string> Foreseen { get; private set; } = ReadOnlySet<string>.Empty;

    public ModWish Copy()
    {
        var copy = new ModWish();
        copy.Become(this);
        return copy;
    }

    /// <summary>A copy that bars the mod, but still names it, so that it can be asked who holds to it even so.</summary>
    public ModWish CopyWithout(string modId)
    {
        ModWish copy = Copy();
        copy.Barred = new Dictionary<string, string>(Barred, StringComparer.Ordinal) { [modId] = string.Empty };
        return copy;
    }

    public void Become(ModWish other)
    {
        Chosen = new HashSet<string>(other.Chosen, StringComparer.Ordinal);
        Reload = new HashSet<string>(other.Reload, StringComparer.Ordinal);
        Marked = new HashSet<string>(other.Marked, StringComparer.Ordinal);
        Stranded = new HashSet<string>(other.Stranded, StringComparer.Ordinal);
        CameAlong = new HashSet<string>(other.CameAlong, StringComparer.Ordinal);
        Barred = other.Barred;
        Foreseen = other.Foreseen;
    }

    public void Leave(string modId)
    {
        Chosen.Remove(modId);
        Reload.Remove(modId);
        Marked.Remove(modId);
        Stranded.Remove(modId);
        CameAlong.Remove(modId);
    }
}
