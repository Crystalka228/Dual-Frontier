using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Modding.Tests.Pipeline;
using Xunit;

namespace DualFrontier.Modding.Tests.Menu;

/// <summary>
/// The menu and the pipeline agree, whatever a player does: what is offered is accepted, and what is not offered for
/// a reason between the mods would be refused. The mods lie on a real disk and do nothing, so the manifests are the
/// only possible reason for a refusal, but for a mod whose code is broken: that one throws when it starts, which no
/// manifest shows, and then all stays as it was. The rules stand here a second time, in the plainest form, because the
/// two sides share their code. Mods fault and are chosen again, and the author writes other manifests while the menu is
/// open, or takes a folder away and brings it back; then the disk can forbid what was chosen before, and the commit has
/// to say so and to change nothing.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class RandomChoicesTests
{
    private const int Sequences = 100;
    private const int Steps = 40;

    // Between the mods of the other sequences much stands in the way. These begin with all of them running, when that can be.
    private const int EverySoManyIsEasy = 2;

    private static readonly string[] Regular = ["tests.r.a", "tests.r.b", "tests.r.c", "tests.r.d", "tests.r.e"];
    private static readonly string[] Shared = ["tests.s.a", "tests.s.b"];
    private static readonly string[] All = [.. Regular, .. Shared];

    // No assembly here has a type that could stand behind it, so a manifest has to declare it.
    private const string OfNobody = "kernel.publish:Some.Event";

    // Of the player and of the engine, and not of the mods among each other.
    private static readonly SwitchObstacleKind[] OtherReasons =
    [
        SwitchObstacleKind.RootMod, SwitchObstacleKind.SharedBase, SwitchObstacleKind.NeedsRestart, SwitchObstacleKind.AtFault,
    ];

    // What the sequences have come across. A rule that none of them meets is not tested by them.
    private readonly HashSet<SwitchObstacleKind> _met = new();

    // What was out of the choice at some time of the session.
    private readonly HashSet<string> _takenOut = new();
    private int _changes;
    private int _refusals;
    private int _broughtByACapability;
    private int _refusedCommits;
    private int _takeOutsThatStayed;
    private int _comebacksWithHolders;
    private int _seenWhileOpen;
    private int _forbiddenByTheDisk;
    private int _chosenAndGone;
    private int _chosenAndBack;

    [Fact]
    public void WhatTheMenuOffers_ThePipelineTakes_AndNothingElse()
    {
        for (int seed = 1; seed <= Sequences; seed++)
            Play(seed);

        _met.Should().Contain(
        [
            SwitchObstacleKind.NeedsMod, SwitchObstacleKind.NeedsOtherVersion, SwitchObstacleKind.NotTheVersionNeeded,
            SwitchObstacleKind.NeedsOtherEngine, SwitchObstacleKind.InACircle, SwitchObstacleKind.ReplacesTheSame,
            SwitchObstacleKind.NeedsCapability,
        ]);
        _broughtByACapability.Should().BeGreaterThan(Sequences / 4);
        _met.Should().Contain(OtherReasons);
        _changes.Should().BeGreaterThan(Sequences);
        _refusals.Should().BeGreaterThan(Sequences / 4);
        _refusedCommits.Should().BeGreaterThan(Sequences / 4);
        _takeOutsThatStayed.Should().BePositive();
        _comebacksWithHolders.Should().BePositive();
        _seenWhileOpen.Should().BeGreaterThan(Sequences / 4);
        _forbiddenByTheDisk.Should().BePositive();
        _chosenAndGone.Should().BePositive();
        _chosenAndBack.Should().BePositive();
    }

    private void Play(int seed)
    {
        var random = new Random(seed);
        bool isEasy = seed % EverySoManyIsEasy == 0;
        var broken = new HashSet<string>();
        using var menu = new DiskMenu(Regular[0]);
        foreach (string modId in All)
            menu.Put(AnyManifest(modId, random, isEasy));
        var done = new List<string>();

        // Whether they go together is another matter; then the sequence begins without them.
        if (isEasy)
            menu.Engine.Apply(All.Select(menu.PathOf).ToArray());

        for (int step = 0; step < Steps; step++)
        {
            string at = $"seed {seed}, after: {string.Join("; ", done)}";
            if (!menu.Controller.IsEditing)
            {
                BetweenSessions(menu, random, isEasy, broken, done);
                menu.Controller.BeginEditing();
                _takenOut.Clear();
            }

            bool isSound = Choice.Of(menu).IsSound();
            string[] inTheWay = menu.Controller.GetEditableState().Where(mod => mod.LoadObstacles.Count > 0).Select(mod => mod.ModId).ToArray();
            (inTheWay.Length == 0).Should().Be(isSound, $"{at}; said at: {string.Join(", ", inTheWay)}; {Choice.Of(menu).Describe()}");
            if (isSound)
                EveryRowIsJudgedRight(menu, at);

            // A folder lists its mods in no order that counts, and a sequence has to be the same each time.
            EditableModInfo[] rows = menu.Controller.GetEditableState().OrderBy(mod => mod.ModId, StringComparer.Ordinal).ToArray();
            _takenOut.UnionWith(rows.Where(mod => mod.Change == ModChange.TakeOut).Select(mod => mod.ModId));
            NobodyGoesOnWithoutWhatItNeeds(rows, at);
            EditableModInfo[] atFault = rows.Where(mod => mod.IsCurrentlyActive && mod.Fault is not null).ToArray();
            EditableModInfo row = atFault.Length > 0 && random.Next(3) == 0
                ? atFault[random.Next(atFault.Length)]
                : rows[random.Next(rows.Length)];
            switch (random.Next(12))
            {
                case < 6:
                    done.Add($"toggle {row.ModId}");
                    (menu.Controller.Toggle(row.ModId, withOthers: true) == ToggleResult.Toggled).Should().Be(row.CanToggle, at);
                    if (isSound)
                        Choice.Of(menu).IsSound().Should().BeTrue($"{at}; toggle {row.ModId}: {Choice.Of(menu).Describe()}");
                    break;
                case < 8:
                    done.Add($"reload {row.ModId}");
                    menu.Controller.Reload(row.ModId, withOthers: true);
                    if (isSound)
                        Choice.Of(menu).IsSound().Should().BeTrue($"{at}; reload {row.ModId}: {Choice.Of(menu).Describe()}");
                    break;
                case 8 when rows.All(other => other.Change == ModChange.None):
                    WhatIsForbidden_IsRefused(menu, row, at);
                    break;
                case 9 when random.Next(3) == 0:
                    AFolderGoesAndComesBack(menu, random, isEasy, broken, done, at);
                    break;
                case 9:
                    WhileTheMenuIsOpen(menu, random, isEasy, broken, done, at);
                    break;
                default:
                    done.Add("commit");
                    Commit(menu, broken, $"{at}; commit");
                    break;
            }
        }
    }

    // The menu looks at the files of loaded mods only. Of the others it hears after a refusal, so a commit follows.
    private void WhileTheMenuIsOpen(
        DiskMenu menu, Random random, bool isEasy, HashSet<string> broken, List<string> done, string at)
    {
        string modId = All[random.Next(All.Length)];
        done.Add($"another {modId} while the menu is open");

        // The menu has been open for a while, so it knows what lies there now.
        menu.Rounds(2);
        string[] stay = Staying(menu);
        long before = menu.Controller.Revision;
        menu.Put(AnyManifest(modId, random, isEasy));
        if (menu.Controller.GetEditableState().Any(row => row.ModId == modId && row.IsCurrentlyActive))
        {
            menu.Rounds(2);
            if (menu.Controller.Revision != before)
                _seenWhileOpen++;
            stay.Should().BeSubsetOf(Staying(menu), at);
        }
        else
        {
            done.Add("commit");
            Commit(menu, broken, $"{at}; {done[^2]}; commit");
        }
    }

    // What is chosen and does not run is gone for a while, or its manifest cannot be read. The menu sees both when
    // another mod gets a new version, and in between it has to judge the rest without it.
    private void AFolderGoesAndComesBack(
        DiskMenu menu, Random random, bool isEasy, HashSet<string> broken, List<string> done, string at)
    {
        IReadOnlyList<EditableModInfo> rows = menu.Controller.GetEditableState();
        string[] chosen = rows.Where(row => row.Change == ModChange.PutIn).Select(row => row.ModId).Order(StringComparer.Ordinal).ToArray();
        string modId = chosen.Length > 0 ? chosen[random.Next(chosen.Length)] : All[random.Next(All.Length)];
        string[] seen = rows.Where(row => row.IsCurrentlyActive && row.ModId != modId).Select(row => row.ModId)
            .Order(StringComparer.Ordinal).ToArray();
        if (seen.Length == 0)
            return;

        ModManifest was = ModLoader.ReadManifestFromDirectory(menu.PathOf(modId));
        bool isUnreadable = random.Next(2) == 0;
        done.Add($"{modId} is {(isUnreadable ? "unreadable" : "gone")} while the menu is open");
        menu.Rounds(2);
        string[] stay = Staying(menu);
        if (isUnreadable)
            File.WriteAllText(Path.Combine(menu.PathOf(modId), TestManifest.FileName), "{ half");
        else
            menu.Delete(modId);
        LetTheFolderBeRead(menu, seen[random.Next(seen.Length)], random, isEasy);

        rows = menu.Controller.GetEditableState();
        if (chosen.Contains(modId) && rows.All(row => row.ModId != modId))
            _chosenAndGone++;
        stay.Should().BeSubsetOf(Staying(menu), $"{at}; {done[^1]}");
        rows.Where(row => !row.IsPendingActive && row.CanToggle && !row.IsCurrentlyActive)
            .Should().NotContain(
                row => row.Manifest.Dependencies.Any(needed => !needed.IsOptional && needed.ModId == modId && rows.All(other => other.ModId != modId)),
                $"{at}; {done[^1]}");

        menu.Put(was);
        if (broken.Contains(modId))
            menu.PutCode(modId, ModKind.Regular, isBroken: true);
        LetTheFolderBeRead(menu, seen[random.Next(seen.Length)], random, isEasy);
        done.Add($"{modId} is back");
        if (chosen.Contains(modId) && menu.Controller.GetEditableState().Any(row => row.ModId == modId && row.IsPendingActive))
            _chosenAndBack++;
        stay.Should().BeSubsetOf(Staying(menu), $"{at}; {done[^1]}");
    }

    // An author can write the same twice, and that is no reason to read.
    private static void LetTheFolderBeRead(DiskMenu menu, string running, Random random, bool isEasy)
    {
        for (int reads = menu.Reads; menu.Reads == reads;)
        {
            menu.Put(AnyManifest(running, random, isEasy));
            menu.Rounds(2);
        }
    }

    // The mods that run, are well and shall go on, in whatever version. One that the player had taken out and that came
    // back for another mod goes again when that one does not need it any more.
    private string[] Staying(DiskMenu menu)
        => menu.Controller.GetEditableState().Where(row => row.IsCurrentlyActive && row.IsPendingActive)
            .Select(row => row.ModId).Except(menu.Engine.Pipeline.GetModsAtFault()).Except(_takenOut).ToArray();

    private static ModManifest AnyManifest(string modId, Random random, bool isEasy)
    {
        bool shared = Shared.Contains(modId);
        var needs = new List<ModDependency>();
        foreach (string other in All)
        {
            if (other != modId && random.Next(100) < 25)
            {
                VersionConstraint? version =
                    random.Next(100) < (isEasy ? 10 : 40) ? VersionConstraint.Parse(random.Next(2) == 0 ? "^1.0.0" : "^2.0.0") : null;
                needs.Add(new ModDependency(other, version, IsOptional: random.Next(2) == 0));
            }
        }
        return new ModManifest
        {
            Id = modId,
            Name = modId,
            Version = random.Next(3) == 0 ? "2.0.0" : "1.0.0",
            Kind = shared ? ModKind.Shared : ModKind.Regular,
            HotReload = random.Next(6) != 0,
            ApiVersion = random.Next(12) == 0 && !isEasy ? VersionConstraint.Parse("^99.0.0") : null,
            Replaces = !shared && random.Next(5) == 0 && !isEasy ? [typeof(ApplyAgainstActiveModsTests.Bridge).FullName!] : [],
            Dependencies = needs,
            Capabilities = isEasy ? ManifestCapabilities.Parse([], []) : AnyCapabilities(modId, shared, needs, random),
        };
    }

    // Each regular mod gives a capability of its own, and some give one that is not named after them.
    private static ManifestCapabilities AnyCapabilities(string modId, bool shared, List<ModDependency> needs, Random random)
    {
        var required = needs.Where(needed => (shared || Regular.Contains(needed.ModId)) && random.Next(100) < 40)
            .Select(needed => OwnOf(needed.ModId)).ToList();
        if (random.Next(5) == 0)
            required.Add(OfNobody);
        List<string> provided = shared ? [] : random.Next(3) == 0 ? [OwnOf(modId), OfNobody] : [OwnOf(modId)];
        return ManifestCapabilities.Parse(required, provided);
    }

    private static string OwnOf(string modId) => $"mod.{modId}.publish:Some.Event";

    private static void BetweenSessions(
        DiskMenu menu, Random random, bool isEasy, HashSet<string> broken, List<string> done)
    {
        if (random.Next(2) == 0)
        {
            string modId = Regular[random.Next(Regular.Length)];
            bool isBroken = broken.Add(modId) || !broken.Remove(modId);
            done.Add($"{(isBroken ? "broken" : "repaired")} code of {modId}");
            menu.PutCode(modId, ModKind.Regular, isBroken);
        }
        if (random.Next(2) == 0)
        {
            string modId = All[random.Next(All.Length)];
            done.Add($"another {modId} on the disk");
            menu.Put(AnyManifest(modId, random, isEasy));
        }
        IReadOnlyList<string> active = menu.Engine.ActiveIds();
        if (active.Count > 0 && random.Next(isEasy ? 2 : 4) == 0)
        {
            string modId = active[random.Next(active.Count)];
            done.Add($"fault of {modId}");
            menu.Fault(modId);
        }
    }

    private void Commit(DiskMenu menu, HashSet<string> broken, string at)
    {
        IReadOnlyList<string> pending = menu.Pending();
        IReadOnlyList<EditableModInfo> rows = menu.Controller.GetEditableState();
        List<string> sharedOnes = rows.Where(row => row.Manifest.Kind == ModKind.Shared).Select(row => row.ModId).ToList();
        IReadOnlyList<string> before = menu.Engine.ActiveIds();
        IReadOnlyList<string> atFault = menu.Engine.Pipeline.GetModsAtFault();
        string[] breaking = rows.Where(row => row.Change is ModChange.PutIn or ModChange.Reload && broken.Contains(row.ModId))
            .Select(row => row.ModId).ToArray();

        if (rows.Any(row => row.Change != ModChange.None))
            _changes++;
        if (rows.Any(row => row.Change == ModChange.Reload && !atFault.Contains(row.ModId)
            && row.Manifest.Dependencies.Any(named => atFault.Contains(named.ModId) && pending.Contains(named.ModId))))
            _comebacksWithHolders++;
        Choice choice = Choice.Of(menu);
        string[] stay = Staying(menu);

        CommitResult result = menu.Controller.Commit();

        string because = $"{at}: {string.Join("; ", result.Errors)}; {choice.Describe()}";
        if (!choice.IsSound())
        {
            _forbiddenByTheDisk++;
            result.Success.Should().BeFalse(because);
            result.NewlyInactiveModIds.Should().BeEmpty(because);
            menu.Engine.ActiveIds().Should().Equal(before, because);
            stay.Should().BeSubsetOf(Staying(menu), because);
            menu.Controller.Cancel();
            return;
        }
        result.Success.Should().Be(breaking.Length == 0, because);
        if (breaking.Length > 0)
        {
            _refusedCommits++;
            if (rows.Any(row => row.Change == ModChange.TakeOut && !atFault.Contains(row.ModId)))
                _takeOutsThatStayed++;
            result.Errors.Select(error => error.ModId).Should().BeEquivalentTo(breaking, because);
            menu.Engine.ActiveIds().Should().Equal(before.Except(atFault), because);
            result.NewlyInactiveModIds.Should().BeEquivalentTo(atFault, because);
            menu.Engine.Loader.GetLoaded().Should().BeEquivalentTo(menu.Engine.ActiveIds(), because);
            stay.Should().BeSubsetOf(Staying(menu), because);
            return;
        }
        menu.Engine.ActiveIds().Should().BeEquivalentTo(pending.Except(sharedOnes), because);
        result.Warnings.Should().OnlyContain(
            warning => warning.Kind == ValidationWarningKind.OptionalDependencyAbsent, because);
    }

    /// <summary>The change that the menu refuses, given to the pipeline: it has to refuse it and to leave all as it is.</summary>
    private void WhatIsForbidden_IsRefused(DiskMenu menu, EditableModInfo row, string at)
    {
        if (row.IsPendingActive || row.CanToggle || HasOtherReason(row))
            return;
        IReadOnlyList<string> before = menu.Engine.ActiveIds();
        Choice after = Choice.Of(menu).With(row.ModId, out bool isComplete);
        if (!isComplete)
            return;

        PipelineResult result = menu.Engine.Exchange(
            after.Chosen.Where(after.IsLoadedAnew).Select(menu.PathOf).ToArray(), after.Reloaded.ToArray());

        _refusals++;
        result.Success.Should().BeFalse($"{at}; {row.ModId} is said to be impossible: {string.Join(", ", row.Switch.Obstacles)}");
        result.UnloadedAtFault.Should().BeEmpty(at);
        menu.Engine.ActiveIds().Should().Equal(before, at);
    }

    // A provider at fault leaves without being asked, so only one that is well and leaves by the choice counts. A shared
    // mod runs no code and stays as long as the scene, whatever leaves.
    private static void NobodyGoesOnWithoutWhatItNeeds(EditableModInfo[] rows, string at)
    {
        string[] leave = rows.Where(row => row.Change == ModChange.TakeOut && row.Fault is null).Select(row => row.ModId).ToArray();
        foreach (EditableModInfo row in rows.Where(row => row is { IsCurrentlyActive: true, Change: ModChange.None, Manifest.Kind: ModKind.Regular }))
        {
            row.Manifest.Dependencies.Where(needed => !needed.IsOptional && leave.Contains(needed.ModId))
                .Should().BeEmpty($"{at}; {row.ModId} goes on as it runs");
        }
    }

    private void EveryRowIsJudgedRight(DiskMenu menu, string at)
    {
        Choice now = Choice.Of(menu);
        foreach (EditableModInfo row in menu.Controller.GetEditableState())
        {
            _met.UnionWith(row.Switch.Obstacles.Select(obstacle => obstacle.Kind));
            string because = $"{at}; the row {row.ModId} says: {string.Join(", ", row.Switch.Obstacles)}";
            if (row.Reload is { } reload && row.Change == ModChange.None)
            {
                Choice reloaded = now.WithReloadOf(row.ModId, out bool canCome);
                string why = $"{at}; the reload of {row.ModId} says: {string.Join(", ", reload.Obstacles)}; with it: {reloaded.Describe()}";
                reload.IsPossible.Should().Be(canCome && reloaded.IsSound(), why);
                if (reload.IsPossible)
                    reload.Others.Should().BeEquivalentTo(reloaded.ChangedSince(now).Where(id => id != row.ModId), why);
            }
            if (row.IsPendingActive || HasOtherReason(row))
                continue;
            Choice after = now.With(row.ModId, out bool isComplete);
            row.CanToggle.Should().Be(isComplete && after.IsSound(), $"{because}; with it: {after.Describe()}");
            if (row.CanToggle && row.Switch.Others.Any(other => row.Manifest.Dependencies.Any(needed => needed.ModId == other && needed.IsOptional)))
                _broughtByACapability++;
            if (row.CanToggle)
                row.Switch.Others.Should().BeEquivalentTo(after.ChangedSince(now).Where(id => id != row.ModId), because);
        }
    }

    // A mod that needs one with such a reason says only that it cannot be had.
    private static bool HasOtherReason(EditableModInfo row)
        => row.Switch.Obstacles.Any(obstacle => OtherReasons.Contains(obstacle.Kind));

    /// <summary>A set of mods and the rules for it.</summary>
    private sealed record Choice(
        HashSet<string> Chosen,
        HashSet<string> Reloaded,
        HashSet<string> CannotComeIn,
        Dictionary<string, ModManifest> Running,
        Dictionary<string, ModManifest> OnDisk,
        HashSet<string> Broken)
    {
        public static Choice Of(DiskMenu menu)
        {
            IReadOnlyList<EditableModInfo> rows = menu.Controller.GetEditableState();
            var onDisk = new Dictionary<string, ModManifest>();
            foreach (string modId in All)
            {
                ModManifest manifest = ModLoader.ReadManifestFromDirectory(menu.PathOf(modId));
                onDisk.Add(modId, menu.Engine.Loader.TryGetLoadedShared(modId)?.Manifest ?? manifest);
            }
            return new Choice(
                rows.Where(row => row.IsPendingActive).Select(row => row.ModId).ToHashSet(),
                rows.Where(row => row.Change == ModChange.Reload).Select(row => row.ModId).ToHashSet(),
                rows.Where(row => !row.IsPendingActive && HasOtherReason(row)).Select(row => row.ModId).ToHashSet(),
                rows.Where(row => row.IsCurrentlyActive).ToDictionary(row => row.ModId, row => row.Manifest),
                onDisk,
                menu.Engine.Pipeline.GetModsAtFault().ToHashSet());
        }

        public bool IsLoadedAnew(string modId)
            => !Running.ContainsKey(modId) || Broken.Contains(modId) || Reloaded.Contains(modId);

        /// <summary>The set with the mod and with all that has to change with it.</summary>
        public Choice With(string modId, out bool isComplete)
        {
            Choice after = this with { Chosen = [.. Chosen], Reloaded = [.. Reloaded] };
            isComplete = after.Bring(modId);
            return after;
        }

        /// <summary>The same for the new version of a mod that runs.</summary>
        public Choice WithReloadOf(string modId, out bool isComplete)
        {
            Choice after = this with { Chosen = [.. Chosen], Reloaded = [.. Reloaded, modId] };
            isComplete = Running[modId].HotReload & after.BringHoldersOf(modId) & after.BringWhatItNeeds(modId);
            return after;
        }

        public IEnumerable<string> ChangedSince(Choice before)
            => Chosen.Except(before.Chosen).Union(Reloaded.Except(before.Reloaded));

        private bool Bring(string modId)
        {
            if (!Chosen.Add(modId))
                return true;
            if (HoldsOf(modId, Chosen.Where(IsLoadedAnew).ToHashSet()))
                Reloaded.Add(modId);
            return !CannotComeIn.Contains(modId) & (!IsLoadedAnew(modId) || BringHoldersOf(modId)) & BringWhatItNeeds(modId);
        }

        // Whoever runs and names a mod that is loaded, or one that names it, can hold something of it.
        private bool BringHoldersOf(string modId)
        {
            var holders = new HashSet<string>([modId]);
            while (Chosen.FirstOrDefault(id => !holders.Contains(id) && HoldsOf(id, holders)) is { } holder)
                holders.Add(holder);
            string[] others = holders.Where(id => id != modId && !Reloaded.Contains(id)).ToArray();
            if (others.Any(id => !Running[id].HotReload))
                return false;
            Reloaded.UnionWith(others);
            return others.Aggregate(true, (all, id) => all & BringWhatItNeeds(id));
        }

        private bool HoldsOf(string modId, HashSet<string> others)
            => Running.TryGetValue(modId, out ModManifest? manifest) && manifest.Kind == ModKind.Regular
                && !Broken.Contains(modId) && manifest.Dependencies.Any(named => others.Contains(named.ModId));

        private bool BringWhatItNeeds(string modId)
        {
            // What it brings in can take it along for a reload, and then the needs of the new version were asked for there.
            bool isLoadedAnew = IsLoadedAnew(modId);
            bool all = true;
            foreach (ModDependency needed in ManifestOf(modId).Dependencies)
            {
                bool wasTakenOut = Running.ContainsKey(needed.ModId) && !Broken.Contains(needed.ModId);
                if ((!needed.IsOptional || OnlyItGives(needed.ModId, modId)) && (isLoadedAnew || wasTakenOut))
                    all &= Bring(needed.ModId);
            }
            return all;
        }

        // Of several that could give it, one that has to be there goes first, then one that is, then the first in the list.
        private bool OnlyItGives(string giver, string modId)
        {
            ModManifest manifest = ManifestOf(modId);
            return manifest.Kind == ModKind.Regular && manifest.Capabilities.Required.Any(token => manifest.Dependencies
                .Where(needed => Gives(needed.ModId, token))
                .OrderBy(needed => needed.IsOptional ? Chosen.Contains(needed.ModId) ? 1 : 2 : 0)
                .FirstOrDefault()?.ModId == giver);
        }

        private bool Gives(string modId, string token) => ManifestOf(modId).Capabilities.ProvidesCapability(token);

        /// <summary>
        /// Whether the mods that come in go together with the engine, with each other and with those that stay, and none
        /// of those holds something of one that is loaded anew.
        /// </summary>
        public bool IsSound()
        {
            string[] arriving = Chosen.Where(IsLoadedAnew).ToArray();
            bool engineFits = arriving.All(id => ManifestOf(id).EffectiveApiVersion.IsSatisfiedBy(ContractsVersion.Current));
            bool versionsFit = Chosen.All(id => ManifestOf(id).Dependencies.All(needed =>
                needed.Version is not { } version || !Chosen.Contains(needed.ModId)
                || (!arriving.Contains(id) && !arriving.Contains(needed.ModId))
                || version.IsSatisfiedBy(ContractsVersion.Parse(ManifestOf(needed.ModId).Version))));
            bool oneReplacer = arriving.All(id => ManifestOf(id).Replaces.Count == 0
                || Chosen.Count(other => ManifestOf(other).Replaces.Count > 0) == 1);
            bool allIsGiven = arriving.Where(id => ManifestOf(id).Kind == ModKind.Regular).All(id =>
                ManifestOf(id).Capabilities.Required.All(token => ManifestOf(id).Dependencies.Any(needed =>
                    Chosen.Contains(needed.ModId) && Gives(needed.ModId, token))));
            bool allAreThere = arriving.All(id =>
                ManifestOf(id).Dependencies.All(needed => needed.IsOptional || Chosen.Contains(needed.ModId)));
            bool nothingOldIsHeld = !Chosen.Any(id => !Reloaded.Contains(id) && HoldsOf(id, arriving.ToHashSet()));
            return allAreThere && nothingOldIsHeld && engineFits && versionsFit && oneReplacer && allIsGiven && arriving.All(id => !LeadsBack(id, id, []));
        }

        private bool LeadsBack(string from, string to, HashSet<string> asked)
            => ManifestOf(from).Dependencies.Any(needed =>
                Chosen.Contains(needed.ModId) && ManifestOf(needed.ModId).Kind == ManifestOf(from).Kind
                && (needed.ModId == to || (asked.Add(needed.ModId) && LeadsBack(needed.ModId, to, asked))));

        public string Describe() => string.Join("; ", Chosen.Select(id =>
            $"{id} {ManifestOf(id).Version}{(IsLoadedAnew(id) ? " anew" : "")} needs {string.Join(", ", ManifestOf(id).Dependencies)}, {ManifestOf(id).Capabilities}"));

        private ModManifest ManifestOf(string modId) => IsLoadedAnew(modId) ? OnDisk[modId] : Running[modId];
    }
}
