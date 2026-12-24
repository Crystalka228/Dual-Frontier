using System;
using System.Collections.Generic;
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
/// two sides share their code.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class RandomChoicesTests
{
    private const int Sequences = 100;
    private const int Steps = 40;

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
    private int _changes;
    private int _refusals;
    private int _broughtByACapability;
    private int _refusedCommits;
    private int _takeOutsThatStayed;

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
    }

    private void Play(int seed)
    {
        var random = new Random(seed);
        var broken = new HashSet<string>();
        using var menu = new DiskMenu(Regular[0]);
        foreach (string modId in All)
            menu.Put(AnyManifest(modId, random));
        var done = new List<string>();

        for (int step = 0; step < Steps; step++)
        {
            string at = $"seed {seed}, after: {string.Join("; ", done)}";
            if (!menu.Controller.IsEditing)
            {
                BetweenSessions(menu, random, broken, done);
                menu.Controller.BeginEditing();
            }

            EveryRowIsJudgedRight(menu, at);
            IReadOnlyList<EditableModInfo> rows = menu.Controller.GetEditableState();
            EditableModInfo row = rows[random.Next(rows.Count)];
            switch (random.Next(10))
            {
                case < 6:
                    done.Add($"toggle {row.ModId}");
                    (menu.Controller.Toggle(row.ModId, withOthers: true) == ToggleResult.Toggled).Should().Be(row.CanToggle, at);
                    break;
                case 6:
                    done.Add($"reload {row.ModId}");
                    menu.Controller.Reload(row.ModId, withOthers: true);
                    break;
                case 7 when rows.All(other => other.Change == ModChange.None):
                    WhatIsForbidden_IsRefused(menu, row, at);
                    break;
                default:
                    done.Add("commit");
                    Commit(menu, broken, $"{at}; commit");
                    break;
            }
        }
    }

    private static ModManifest AnyManifest(string modId, Random random)
    {
        bool shared = Shared.Contains(modId);
        var needs = new List<ModDependency>();
        foreach (string other in All)
        {
            if (other != modId && random.Next(100) < 25)
            {
                VersionConstraint? version =
                    random.Next(100) < 40 ? VersionConstraint.Parse(random.Next(2) == 0 ? "^1.0.0" : "^2.0.0") : null;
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
            ApiVersion = random.Next(12) == 0 ? VersionConstraint.Parse("^99.0.0") : null,
            Replaces = !shared && random.Next(5) == 0 ? [typeof(ApplyAgainstActiveModsTests.Bridge).FullName!] : [],
            Dependencies = needs,
            Capabilities = AnyCapabilities(modId, shared, needs, random),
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

    private static void BetweenSessions(DiskMenu menu, Random random, HashSet<string> broken, List<string> done)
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
            menu.Put(AnyManifest(modId, random));
        }
        IReadOnlyList<string> active = menu.Engine.ActiveIds();
        if (active.Count > 0 && random.Next(4) == 0)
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

        CommitResult result = menu.Controller.Commit();

        string because = $"{at}: {string.Join("; ", result.Errors)}";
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

        PipelineResult result = menu.Engine.Apply(
            after.Chosen.Where(after.IsLoadedAnew).Where(after.OnDisk.ContainsKey).Select(menu.PathOf).ToArray());

        _refusals++;
        result.Success.Should().BeFalse($"{at}; {row.ModId} is said to be impossible: {string.Join(", ", row.Switch.Obstacles)}");
        result.UnloadedAtFault.Should().BeEmpty(at);
        menu.Engine.ActiveIds().Should().Equal(before, at);
    }

    private void EveryRowIsJudgedRight(DiskMenu menu, string at)
    {
        Choice now = Choice.Of(menu);
        foreach (EditableModInfo row in menu.Controller.GetEditableState())
        {
            _met.UnionWith(row.Switch.Obstacles.Select(obstacle => obstacle.Kind));
            string because = $"{at}; the row {row.ModId} says: {string.Join(", ", row.Switch.Obstacles)}";
            if (row.IsPendingActive || HasOtherReason(row))
                continue;
            Choice after = now.With(row.ModId, out bool isComplete);
            row.CanToggle.Should().Be(isComplete && after.IsSound(), $"{because}; with it: {after.Describe()}");
            if (row.CanToggle && row.Switch.Others.Any(other => row.Manifest.Dependencies.Any(needed => needed.ModId == other && needed.IsOptional)))
                _broughtByACapability++;
            if (row.CanToggle)
                row.Switch.Others.Should().BeEquivalentTo(after.Chosen.Except(now.Chosen).Where(id => id != row.ModId), because);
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

        /// <summary>The set with the mod and with all that has to come with it.</summary>
        public Choice With(string modId, out bool isComplete)
        {
            Choice after = this with { Chosen = [.. Chosen] };
            isComplete = true;
            var bring = new Queue<string>([modId]);
            while (bring.TryDequeue(out string? next))
            {
                if (!after.Chosen.Add(next))
                    continue;
                isComplete &= !CannotComeIn.Contains(next);
                foreach (ModDependency needed in ManifestOf(next).Dependencies)
                {
                    bool wasTakenOut = Running.ContainsKey(needed.ModId) && !Broken.Contains(needed.ModId);
                    if ((!needed.IsOptional || after.OnlyItGives(needed.ModId, next)) && (IsLoadedAnew(next) || wasTakenOut))
                        bring.Enqueue(needed.ModId);
                }
            }
            return after;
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

        /// <summary>Whether the mods that come in go together with the engine, with each other and with those that stay.</summary>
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
            return engineFits && versionsFit && oneReplacer && allIsGiven && arriving.All(id => !LeadsBack(id, id, []));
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
