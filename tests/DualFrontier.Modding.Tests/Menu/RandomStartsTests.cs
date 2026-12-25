using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Application.Settings;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Modding;
using Xunit;

namespace DualFrontier.Modding.Tests.Menu;

/// <summary>
/// The rule of a start over disks that nobody has thought of: a switched-on mod is left out only when it cannot start beside
/// those that start, but for mods that exclude each other, where only the player can say which one goes. In the sparse
/// worlds most mods could start, in the dense ones few.
/// </summary>
public sealed class RandomStartsTests
{
    private const int Worlds = 1500;
    private const string Root = "tests.w.root";
    private const string Gone = "tests.w.gone";

    private static readonly string[] Tokens = ["kernel.publish:Some.Event", "kernel.publish:Other.Event"];
    private static readonly string[] Systems = ["Some.System", "Other.System"];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoModIsLeftOut_ThatCouldStartBesideTheOthers(bool isDense)
    {
        int leftOut = 0, undecided = 0;
        for (int seed = 0; seed < Worlds; seed++)
        {
            World world = World.Any(seed, isDense);
            StartChoice start = world.Resolve(world.SwitchedOn);
            string[] starting = world.SwitchedOn.Except(start.LeftOut.Select(mod => mod.ModId)).ToArray();
            string because = $"dense {isDense}, seed {seed}";
            world.IsSound(Running(start)).Should().BeTrue(because);
            world.Resolve(starting).LeftOut.Should().BeEmpty(because);

            string[] could = start.LeftOut.Where(mod => mod.Kind is ModLeftOut.Refused or ModLeftOut.NeedsAnother)
                .Select(mod => mod.ModId).Where(modId => world.Resolve([.. starting, modId]).LeftOut.Count == 0).ToArray();
            leftOut += start.LeftOut.Count;
            undecided += could.Length;

            // All that could are there together, so each of them has a rival, or needs one that has.
            HashSet<string> excluded = could.Length == 0 ? [] : world.ExcludedAmong([.. starting, .. could]);
            foreach (string modId in could)
                Running(world.Resolve([.. starting, modId])).Overlaps(excluded).Should().BeTrue($"{because}: {modId} could start");
        }
        leftOut.Should().BeGreaterThan(Worlds);
        undecided.Should().BePositive("else the exception is not tested");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheMenuAndAStart_SayTheSame_InWhateverOrder(bool isDense)
    {
        for (int seed = 0; seed < Worlds; seed++)
        {
            World world = World.Any(seed, isDense);
            string because = $"dense {isDense}, seed {seed}";
            string said = Say(world.Resolve(world.SwitchedOn));
            Say((world with { Disk = world.Disk.Reverse().ToArray() }).Resolve(world.SwitchedOn.Reverse().ToArray())).Should().Be(said, because);

            foreach (ModManifest mod in world.Disk)
            {
                ModChoice menu = world.Open(world.SwitchedOn);
                Say(menu).Should().Be(said, because);
                if (!menu.JudgeSwitch(mod.Id).IsPossible)
                    continue;
                menu.Switch(mod.Id);
                World after = world with { Off = world.Off.Except(menu.SwitchedOnAgain()).ToHashSet() };
                Say(menu).Should().Be(Say(after.Resolve(menu.SwitchedOnByThePlayer())), $"{because}: {mod.Id} is switched");
            }
        }
    }

    private static HashSet<string> Running(StartChoice start) => [Root, .. start.Groups.SelectMany(group => group)];

    private static string Say(StartChoice start)
        => $"{string.Join(",", Running(start).Order(StringComparer.Ordinal))} | {string.Join(",", start.CameAlong)} | {string.Join(";", start.LeftOut)}";

    private static string Say(ModChoice menu) => Say(new StartChoice(menu.GroupsOfTheStart(), menu.CameAlong(), menu.LeftOut()));

    private sealed record World(ModManifest[] Disk, string[] SwitchedOn, HashSet<string> Off)
    {
        public static World Any(int seed, bool isDense)
        {
            var random = new Random(seed);
            string[] ids = Enumerable.Range(0, 3 + random.Next(5)).Select(number => $"tests.w.{(char)('a' + number)}").ToArray();
            return new World(
                [new ModManifest { Id = Root, Name = Root, Version = "1.0.0" }, .. ids.Select(id => AnyManifest(id, ids, random, isDense))],
                ids.Where(_ => random.Next(2) == 0).ToArray(),
                ids.Where(_ => random.Next(10) == 0).ToHashSet());
        }

        public StartChoice Resolve(IReadOnlyCollection<string> switchedOn)
            => StartChoice.Resolve(Discover(), [Root], switchedOn, OffRecordOf);

        public ModChoice Open(IReadOnlyCollection<string> switchedOn)
            => new(new NothingLoaded(), Discover(), new HashSet<string> { Root }, new HashSet<string>(), switchedOn, OffRecordOf);

        public bool IsSound(IEnumerable<string> modIds)
            => ManifestRules.Judge(
                modIds.ToDictionary(id => id, id => Disk.Single(mod => mod.Id == id)), new Dictionary<string, ModManifest>(),
                new KernelCapabilityRegistry()).Count == 0;

        public HashSet<string> ExcludedAmong(IReadOnlyCollection<string> switchedOn)
            => Open(switchedOn).Rows(_ => null, _ => false)
                .Where(row => row.LoadObstacles.Any(
                    obstacle => obstacle.Kind is SwitchObstacleKind.ReplacesTheSame or SwitchObstacleKind.InACircle))
                .Select(row => row.ModId).ToHashSet();

        private static ModManifest AnyManifest(string modId, string[] ids, Random random, bool isDense)
        {
            bool shared = random.Next(8) == 0;
            return new ModManifest
            {
                Id = modId,
                Name = modId,
                Version = random.Next(4) == 0 ? "2.0.0" : "1.0.0",
                Kind = shared ? ModKind.Shared : ModKind.Regular,
                ApiVersion = random.Next(25) == 0 ? VersionConstraint.Parse("^99.0.0") : null,
                Replaces = shared ? [] : Systems.Where(_ => random.Next(6) == 0).ToArray(),
                Dependencies = ids.Append(Root).Append(Gone)
                    .Where(other => other != modId && random.Next(100) < (other == Gone ? 8 : isDense ? 35 : 22))
                    .Select(other => new ModDependency(other, AnyVersion(random), IsOptional: random.Next(2) == 0)).ToArray(),
                Capabilities = ManifestCapabilities.Parse(
                    shared ? [] : Tokens.Where(_ => random.Next(isDense ? 2 : 5) == 0).ToArray(),
                    Tokens.Where(_ => random.Next(isDense ? 2 : 4) == 0).ToArray()),
            };
        }

        private static VersionConstraint? AnyVersion(Random random)
            => random.Next(5) != 0 ? null : VersionConstraint.Parse(random.Next(2) == 0 ? "^1.0.0" : "^2.0.0");

        private ModOffRecord? OffRecordOf(string modId) => Off.Contains(modId) ? StartGame.Broke : null;

        private ModDiscovery Discover()
            => ModDiscovery.Of(Disk.Select((manifest, folder) => new DiscoveredModInfo($"{folder}", manifest)).ToList());
    }
}
