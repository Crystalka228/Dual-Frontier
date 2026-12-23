using System.Collections.Generic;
using DualFrontier.Application.Modding;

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
    /// What a commit that went well has done. <paramref name="before"/> is the list as it was when the commit
    /// began: the result names no shared mod that came in, and the list does.
    /// </summary>
    public static IReadOnlyList<ChangeClause> Done(CommitResult result, MenuList before, MenuTexts texts)
    {
        var on = new List<string>(result.NewlyActiveModIds);
        foreach (MenuItem item in before.Items)
        {
            if (item.Mod is { Change: ModChange.PutIn, Manifest.Kind: Contracts.Modding.ModKind.Shared } mod)
                on.Add(mod.ModId);
        }
        var off = new List<string>();
        var offBroken = new List<string>();
        foreach (string modId in result.NewlyInactiveModIds)
            (Holds(result.UnloadedAtFault, modId) ? offBroken : off).Add(modId);

        var clauses = new List<ChangeClause>();
        Add(clauses, Tone.Good, before.NamesOf(on), MenuText.DoneOn, MenuText.OnCount, texts);
        Add(clauses, Tone.Good, before.NamesOf(result.ReloadedModIds), MenuText.DoneReload, MenuText.ReloadCount, texts);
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
