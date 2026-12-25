using System.Collections.Generic;
using System.Globalization;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;

namespace DualFrontier.Launcher.ModMenu;

/// <summary>One thing that is said of a change of the mods.</summary>
/// <param name="Tone">What it means.</param>
/// <param name="Text">With the names of the mods.</param>
/// <param name="Short">With their number, for a line that has no room for the names.</param>
internal readonly record struct ChangeClause(Tone Tone, string Text, string Short);

/// <summary>Puts into words what a commit will do, does and has done.</summary>
internal static class ChangeWords
{
    /// <summary>What the next commit will do; empty when it would do nothing.</summary>
    public static IReadOnlyList<ChangeClause> Planned(MenuList list, MenuTexts texts)
    {
        var on = new List<string>();
        var off = new List<string>();
        var offBroken = new List<string>();
        var anew = new List<string>();
        foreach (MenuItem item in list.Items)
        {
            List<string>? names = item.Mod?.Change switch
            {
                ModChange.PutIn => on,
                ModChange.TakeOut => item.IsBroken ? offBroken : off,
                ModChange.Reload => anew,
                _ => null,
            };
            names?.Add(item.Name);
        }

        var clauses = new List<ChangeClause>();
        Add(clauses, Tone.Good, on, MenuText.On, MenuText.OnCount, texts);
        Add(clauses, Tone.Accent, anew, MenuText.Reload, MenuText.ReloadCount, texts);
        Add(clauses, Tone.Warning, off, MenuText.Off, MenuText.OffCount, texts);
        Add(clauses, Tone.Bad, offBroken, MenuText.OffBroken, MenuText.OffBrokenCount, texts);
        return clauses;
    }

    /// <summary>
    /// What has become of a refused commit: whether anything of it was done, which mods are off by it, and which run on
    /// in the version they were to be loaded anew from. A refusal turns off nothing but the mods at fault. When new code
    /// had already started, the world can hold what it wrote, so only the mods are said to be as they were.
    /// </summary>
    public static IReadOnlyList<ChangeClause> Refused(CommitResult result, MenuList list, MenuTexts texts)
    {
        MenuText title = result.NewlyInactiveModIds.Count > 0 ? MenuText.RefusedInPart
            : result.WorldMayHaveChanged ? MenuText.ModsAsBefore : MenuText.NothingChanged;
        string what = texts[title];
        var clauses = new List<ChangeClause> { new(Tone.Bad, what, what) };
        Add(clauses, Tone.Warning, list.NamesOf(result.NewlyInactiveModIds), MenuText.AlreadyOff, MenuText.AlreadyOffCount, texts);

        var old = new List<string>();
        foreach (MenuItem item in list.Items)
        {
            // The mark of a restart stays after a refusal. A mod at fault has one too, and does not run on.
            if (item.Mod is { Change: ModChange.Reload, IsCurrentlyActive: true } && !item.IsBroken)
                old.Add(item.Name);
        }
        if (old.Count > 0)
        {
            string text = texts.Counted(MenuText.OldVersionRunsOn, old.Count, texts.List(old));
            string shorter = old.Count == 1
                ? text
                : texts.Counted(MenuText.OldVersionRunsOn, old.Count, old.Count.ToString(CultureInfo.InvariantCulture));
            clauses.Add(new ChangeClause(Tone.Plain, text, shorter));
        }
        return clauses;
    }

    /// <summary>
    /// What the player can do after a refused commit: turn off the refused mods, or, when all of them run and were to be
    /// restarted, mend them, or leave them as they are where that can be. When no mod of the list is one, there is
    /// nothing to undo, and it is the reason itself, for which only the footer has a place then; null when nobody has
    /// given one.
    /// </summary>
    public static string? AdviceAfter(CommitResult refusal, MenuList list, MenuTexts texts)
    {
        bool refusesARestart = false;
        bool canStay = true;
        foreach (MenuItem item in list.Items)
        {
            if (item.IsRefusedRestart)
            {
                refusesARestart = true;
                canStay &= item.CanStayAsItRuns;
            }
            else if (item.IsRefused)
            {
                return texts[MenuText.RefusedAdvice];
            }
        }
        if (refusesARestart)
            return texts[canStay ? MenuText.RestartRefusedAdvice : MenuText.RestartRefusedLockedAdvice];
        if (refusal.Errors.Count == 0)
            return null;
        ValidationError error = refusal.Errors[0];
        return $"{list.NameOf(error.ModId)}. {new ModWords(list, texts).SentenceOf(error)}";
    }

    /// <summary>
    /// That the world holds what refused code wrote into it. A mod that was to be restarted had a new version; one that
    /// was to be turned on had none, and is spoken of as the mod. Each that was to come can have written, also one that
    /// is not refused itself, so with both among them it is the new code. A library runs none.
    /// </summary>
    public static string WorldWrittenAfter(MenuList list, MenuTexts texts)
    {
        bool aNewMod = false;
        bool aNewVersion = false;
        foreach (MenuItem item in list.Items)
        {
            aNewMod |= item.Mod is { Change: ModChange.PutIn, Manifest.Kind: ModKind.Regular };
            aNewVersion |= item.Mod is { Change: ModChange.Reload };
        }
        return texts[
            aNewMod && aNewVersion ? MenuText.WorldWasWrittenByNewCode
            : aNewMod ? MenuText.WorldWasWrittenByNewMod : MenuText.WorldWasWritten];
    }

    /// <summary>
    /// What the commits of one session have done together, the refused ones among them; empty when that is nothing. A mod
    /// that one has turned off and a later one has brought back was restarted.
    /// </summary>
    /// <param name="results">In the order in which they were made; only the last can have gone well.</param>
    /// <param name="before">
    /// The list as it was when the last one began: a result names no shared mod that came in, and the list does.
    /// </param>
    /// <param name="texts">The language.</param>
    public static IReadOnlyList<ChangeClause> Done(IReadOnlyList<CommitResult> results, MenuList before, MenuTexts texts)
    {
        var on = new List<string>();
        var anew = new List<string>();
        var off = new List<string>();
        var offBroken = new List<string>();
        foreach (CommitResult result in results)
        {
            foreach (string modId in result.NewlyInactiveModIds)
                (Holds(result.UnloadedAtFault, modId) ? offBroken : off).Add(modId);
            foreach (string modId in result.NewlyActiveModIds)
                (off.Remove(modId) || offBroken.Remove(modId) ? anew : on).Add(modId);
            anew.AddRange(result.ReloadedModIds);
        }
        if (results.Count > 0 && results[^1].Success)
        {
            foreach (MenuItem item in before.Items)
            {
                if (item.Mod is { Change: ModChange.PutIn, Manifest.Kind: ModKind.Shared } mod)
                    on.Add(mod.ModId);
            }
        }

        var clauses = new List<ChangeClause>();
        Add(clauses, Tone.Good, before.NamesOf(on), MenuText.DoneOn, MenuText.OnCount, texts);
        Add(clauses, Tone.Good, before.NamesOf(anew), MenuText.DoneReload, MenuText.ReloadCount, texts);
        Add(clauses, Tone.Plain, before.NamesOf(off), MenuText.DoneOff, MenuText.OffCount, texts);
        Add(clauses, Tone.Bad, before.NamesOf(offBroken), MenuText.DoneOffBroken, MenuText.OffBrokenCount, texts);
        return clauses;
    }

    /// <summary>What a commit does in one of its steps.</summary>
    public static string StepOf(ModChangeStep step, MenuList list, MenuTexts texts)
    {
        string name = step.ModId is { } id ? list.NameOf(id) : "";
        return step.Stage switch
        {
            ModChangeStage.Unloading => texts.With(MenuText.StepUnloading, name),
            ModChangeStage.WaitingForMemory => texts.With(MenuText.StepMemory, name),
            ModChangeStage.Loading => texts.With(MenuText.StepLoading, name),
            ModChangeStage.Starting => texts.With(MenuText.StepStarting, name),
            ModChangeStage.Scheduling => texts[MenuText.StepScheduling],
            ModChangeStage.Seeding => texts.With(MenuText.StepSeeding, name),
            _ => texts[MenuText.StepChecking],
        };
    }

    /// <summary>The result as one line for the log, by the ids of the mods.</summary>
    public static string LineOf(CommitResult result)
    {
        var parts = new List<string>();
        Add("on", result.NewlyActiveModIds);
        Add("loaded anew", result.ReloadedModIds);
        Add("off", result.NewlyInactiveModIds);
        Add("at fault", result.UnloadedAtFault);
        string what = parts.Count == 0 ? "nothing changed" : string.Join("; ", parts);
        return result.Success ? $"the mods were changed: {what}" : $"a change of the mods was refused: {what}";

        void Add(string word, IReadOnlyList<string> modIds)
        {
            if (modIds.Count > 0)
                parts.Add($"{word}: {string.Join(", ", modIds)}");
        }
    }

    private static void Add(
        List<ChangeClause> clauses, Tone tone, IReadOnlyList<string> names, MenuText text, MenuText count, MenuTexts texts)
    {
        if (names.Count > 0)
        {
            clauses.Add(new ChangeClause(
                tone, texts.Counted(text, names.Count, texts.List(names)), texts.Counted(count, names.Count)));
        }
    }

    private static bool Holds(IReadOnlyList<string> modIds, string modId)
    {
        foreach (string id in modIds)
        {
            if (id == modId)
                return true;
        }
        return false;
    }
}
