using System;
using System.Collections.Generic;
using System.IO;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;

namespace DualFrontier.Launcher.ModMenu;

/// <summary>
/// The rows of the list, made from what the controller shows. First the mods of the player, then the folders that
/// hold no mod, then the parts of the game: what can be switched stands where the eye falls. In each part the
/// names give the order, so that a mod keeps its place when it is switched and when the disk is read again.
/// </summary>
internal sealed class MenuList
{
    public static readonly MenuList Empty = new([], 0);

    private MenuList(IReadOnlyList<MenuItem> items, int group)
    {
        Items = items;
        Group = group;
    }

    public IReadOnlyList<MenuItem> Items { get; }

    /// <summary>The first row that is a part of the game; the number of rows when there is none.</summary>
    public int Group { get; }

    /// <param name="mods">The rows of the controller.</param>
    /// <param name="problems">The folders that hold no mod.</param>
    /// <param name="refusal">The last commit when it was refused; null otherwise.</param>
    /// <param name="texts">The language.</param>
    public static MenuList Of(
        IReadOnlyList<EditableModInfo> mods,
        IReadOnlyList<ModDiscoveryProblem> problems,
        CommitResult? refusal,
        MenuTexts texts)
    {
        Dictionary<string, ValidationError> refusals = RefusalsOf(mods, refusal);
        var ofThePlayer = new List<MenuItem>();
        var ofTheGame = new List<MenuItem>();
        foreach (EditableModInfo mod in mods)
            (mod.IsRoot ? ofTheGame : ofThePlayer).Add(ItemOf(mod, refusals.GetValueOrDefault(mod.ModId), texts));
        ofThePlayer.Sort(MenuItem.ByName);
        ofTheGame.Sort(MenuItem.ByName);

        var broken = new List<MenuItem>();
        foreach (ModDiscoveryProblem problem in problems)
            broken.Add(ItemOf(problem, texts));
        broken.Sort(MenuItem.ByName);

        ofThePlayer.AddRange(broken);
        int group = ofThePlayer.Count;
        ofThePlayer.AddRange(ofTheGame);
        return new MenuList(ofThePlayer, group);
    }

    /// <summary>The row with the key, or -1.</summary>
    public int IndexOf(string? key)
    {
        for (int i = 0; i < Items.Count; i++)
        {
            if (Items[i].Key == key)
                return i;
        }
        return -1;
    }

    /// <summary>The name of a mod as the list shows it, or its id when it is not there.</summary>
    public string NameOf(string modId)
    {
        foreach (MenuItem item in Items)
        {
            if (item.Mod?.ModId == modId)
                return item.Name;
        }
        return modId;
    }

    /// <summary>The names of mods, in the order of their ids.</summary>
    public IReadOnlyList<string> NamesOf(IReadOnlyList<string> modIds)
    {
        var names = new string[modIds.Count];
        for (int i = 0; i < names.Length; i++)
            names[i] = NameOf(modIds[i]);
        return names;
    }

    /// <summary>The name a manifest gives, or the id when it gives none.</summary>
    public static string NameIn(string modId, string manifestName)
        => string.IsNullOrWhiteSpace(manifestName) ? modId : manifestName.ReplaceLineEndings(" ").Trim();

    /// <summary>
    /// The errors of a refused commit, each at a mod that the commit was to bring in, because that is what the player can
    /// take back. An error can name another one: then it stands at those that need that mod. When it names no mod, and
    /// nothing else is said, nobody knows better and it stands at all of them. But the others are not to blame for a mod
    /// that the commit does not bring in any more.
    /// </summary>
    private static Dictionary<string, ValidationError> RefusalsOf(IReadOnlyList<EditableModInfo> mods, CommitResult? refusal)
    {
        var refusals = new Dictionary<string, ValidationError>(StringComparer.Ordinal);
        if (refusal is null)
            return refusals;

        var manifests = new Dictionary<string, ModManifest>(StringComparer.Ordinal);
        var running = new HashSet<string>(StringComparer.Ordinal);
        var coming = new List<string>();
        foreach (EditableModInfo mod in mods)
        {
            manifests[mod.ModId] = mod.Manifest;
            if (mod.IsCurrentlyActive)
                running.Add(mod.ModId);
            if (mod.IsPendingActive && mod.Change != ModChange.None)
                coming.Add(mod.ModId);
        }

        var elsewhere = new List<ValidationError>();
        foreach (ValidationError error in refusal.Errors)
        {
            if (coming.Contains(error.ModId))
                refusals.TryAdd(error.ModId, error);
            else
                elsewhere.Add(error);
        }
        foreach (ValidationError error in elsewhere)
        {
            foreach (string modId in coming)
            {
                if (Needs(modId, error.ModId, manifests, new HashSet<string>(StringComparer.Ordinal)))
                    refusals.TryAdd(modId, error);
            }
        }
        if (refusals.Count == 0 && elsewhere.Find(error => !IsOfAnotherMod(error)) is { } ofNobody)
        {
            foreach (string modId in coming)
                refusals.Add(modId, ofNobody);
        }
        return refusals;

        // One whose folder is gone has no row; then the file at fault is a file of that one. A mod that runs and needs
        // one of those that come can be refused for what they bring.
        bool IsOfAnotherMod(ValidationError error)
        {
            if (!manifests.ContainsKey(error.ModId))
                return error.FileAtFault;
            foreach (string modId in coming)
            {
                if (running.Contains(error.ModId) && Needs(error.ModId, modId, manifests, new HashSet<string>(StringComparer.Ordinal)))
                    return false;
            }
            return true;
        }
    }

    private static bool Needs(
        string modId, string otherId, Dictionary<string, ModManifest> manifests, HashSet<string> asked)
    {
        if (!asked.Add(modId) || !manifests.TryGetValue(modId, out ModManifest? manifest))
            return false;
        foreach (ModDependency needed in manifest.Dependencies)
        {
            if (needed.ModId == otherId || Needs(needed.ModId, otherId, manifests, asked))
                return true;
        }
        return false;
    }

    private static MenuItem ItemOf(EditableModInfo mod, ValidationError? refusal, MenuTexts texts)
    {
        bool isBroken = mod is { IsCurrentlyActive: true, Fault.IsCounted: true };
        // A mod that runs and is well goes on running when its restart is refused, and the row says what it does.
        bool runsOn = mod.IsCurrentlyActive && !isBroken;
        (MenuText state, Tone tone) = (refusal is not null && !runsOn, isBroken, mod.IsCurrentlyActive) switch
        {
            (true, _, _) => (MenuText.StateRefused, Tone.Bad),
            (_, true, _) => (MenuText.StateBroken, Tone.Bad),
            (_, _, true) => (MenuText.StateRunning, Tone.Good),
            _ => (MenuText.StateOff, Tone.Quiet),
        };
        (MenuText? tag, Tone tagTone) = mod.Change switch
        {
            ModChange.PutIn => (MenuText.WillTurnOn, Tone.Good),
            ModChange.TakeOut => (MenuText.WillTurnOff, Tone.Warning),
            ModChange.Reload => (MenuText.WillReload, Tone.Accent),
            // A row has one tag, and what the commit will do goes before what is on the disk.
            _ => mod.NewVersionOnDisk ? (MenuText.NewOnDisk, Tone.Warning) : ((MenuText?)null, Tone.Quiet),
        };
        return new MenuItem
        {
            Key = mod.ModId,
            Name = NameIn(mod.ModId, mod.Manifest.Name),
            Id = mod.ModId,
            Version = mod.Manifest.Version,
            State = texts[state],
            StateTone = tone,
            Tag = tag is { } text ? texts[text] : null,
            TagTone = tagTone,
            Mod = mod,
            Refusal = refusal,
        };
    }

    // An id is no path and a path is no id, so the keys of the two kinds cannot meet.
    private static MenuItem ItemOf(ModDiscoveryProblem problem, MenuTexts texts) => new()
    {
        Key = problem.Paths[0],
        Name = problem.RepeatedId ?? Path.GetFileName(problem.Paths[0]),
        Id = texts.List(FoldersOf(problem)),
        State = texts[problem.RepeatedId is null ? MenuText.StateUnreadable : MenuText.StateRepeated],
        StateTone = Tone.Bad,
        Problem = problem,
    };

    /// <summary>The folders of a problem as the player finds them beside the game.</summary>
    public static IReadOnlyList<string> FoldersOf(ModDiscoveryProblem problem)
    {
        var folders = new string[problem.Paths.Count];
        for (int i = 0; i < folders.Length; i++)
        {
            string path = Path.TrimEndingDirectorySeparator(problem.Paths[i]);
            string? parent = Path.GetFileName(Path.GetDirectoryName(path));
            folders[i] = string.IsNullOrEmpty(parent) ? Path.GetFileName(path) : $"{parent}/{Path.GetFileName(path)}";
        }
        return folders;
    }
}
