using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using DualFrontier.Application.Bridge;
using DualFrontier.Application.Distribution;
using DualFrontier.Application.Loop;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Distribution;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Interop;
using DualFrontier.Modding.Tests.Pipeline;
using Xunit;

namespace DualFrontier.Modding.Tests.Menu;

/// <summary>
/// Two directories with one mod id (MOD_OS_ARCHITECTURE section 1.5, one mod per id). The start refuses
/// them. The mod menu must not choose one: it offers neither and names both, and goes on with the rest.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class RepeatedIdTests
{
    private const string Twin = "tests.menu.twin";
    private const string Other = "tests.menu.other";

    [Fact]
    public void TheMenu_OffersNeitherTwin_AndSaysWhy()
    {
        using var h = new ApplyHarness();
        var controller = new ModMenuController(h.Pipeline, new Found("first", "second"));
        controller.BeginEditing();

        controller.GetEditableState().Select(row => row.ModId).Should().Equal(Other);
        controller.CanToggle(Twin).Should().BeFalse();
        controller.Toggle(Twin).Should().Be(ToggleResult.RejectedRepeatedId);
        controller.DiscoveryProblems.Should().ContainSingle()
            .Which.Message.Should().Contain(Twin).And.Contain("'first'").And.Contain("'second'");

        controller.Commit().Success.Should().BeTrue();
        h.ActiveIds().Should().BeEmpty();
        controller.DiscoveryProblems.Should().BeEmpty("they belong to the session");
    }

    /// <summary>
    /// The running mod is one mod, whatever lies in the directory by now, so it can go. It cannot come back
    /// before the player has cleared up.
    /// </summary>
    [Fact]
    public void AnActiveMod_ThatHasATwinOnDisk_CanBeTakenOutAndNotPutIn()
    {
        using var h = new ApplyHarness();
        h.Apply(h.Add(Twin, _ => { }, manifest: Found.Manifest(Twin))).Success.Should().BeTrue();
        var controller = new ModMenuController(h.Pipeline, new Found("first", "second"));
        controller.BeginEditing();

        controller.GetEditableState().Select(row => row.ModId).Should().Equal(Twin, Other);
        controller.Toggle(Twin).Should().Be(ToggleResult.Toggled);
        controller.Commit().NewlyInactiveModIds.Should().Equal(Twin);

        controller.BeginEditing();
        controller.Toggle(Twin).Should().Be(ToggleResult.RejectedRepeatedId);
    }

    /// <summary>
    /// A mod can be in the choice and leave the active set without the player: a refused commit first
    /// unloads the mods that faulted.
    /// </summary>
    [Fact]
    public void ATwinThatFellOutOfTheActiveSet_IsNotLeftOutInSilence()
    {
        using var h = new ApplyHarness();
        h.Apply(h.Add(Twin, _ => { }, manifest: Found.Manifest(Twin))).Success.Should().BeTrue();
        h.Add(Other, _ => throw new InvalidOperationException("deliberate failure"));
        var controller = new ModMenuController(h.Pipeline, new Found("first", "second"));
        controller.BeginEditing();
        h.Pipeline.GetFaultHandlerForTests().ReportFault(Faults.Report(Twin, "deliberate fault"));
        controller.Toggle(Other);
        controller.Commit().Success.Should().BeFalse();
        controller.Toggle(Other);

        CommitResult second = controller.Commit();

        h.ActiveIds().Should().BeEmpty();
        second.Warnings.Should().ContainSingle(warning => warning.ModId == Twin)
            .Which.Message.Should().Contain("'first'").And.Contain("'second'");
    }

    [Fact]
    public void TheStartAndTheMenu_DecideFromOneList()
    {
        using var distribution = new TemporaryMods(EngineComposer.ModsDirectoryName);
        distribution.Write(Twin, "regular");
        Directory.Move(Path.Combine(distribution.Root, Twin), Path.Combine(distribution.Root, "renamed"));
        distribution.Write(Twin, "regular");
        distribution.Write(Other, "regular");
        ModDiscovery discovery = new DefaultModDiscoverer(distribution.Root).Discover();

        Action start = () => EngineComposer.CreateSession(
            new PresentationBridge(), Manifest(Other), Path.GetDirectoryName(distribution.Root)!).Dispose();

        ModDiscoveryProblem problem = discovery.Problems.Should().ContainSingle().Subject;
        start.Should().Throw<CannotStartException>().WithMessage(
            $"the game holds the mod '{Twin}' twice, in '{problem.Paths[0]}' and in '{problem.Paths[1]}'*",
            "a folder with a leftover is not the folder that was unpacked, whether or not a root mod has it");
    }

    private static DistributionManifest Manifest(string rootMod) => new(
        ManifestVersion: DistributionManifest.SupportedVersion,
        Product: new ProductInfo("tests.menu", "Repeated Id", "1.0.0"),
        RootMods: [rootMod],
        Scenario: new ScenarioConfig(
            Id: "none", WorldSeed: 0, MapWidth: 4, MapHeight: 4, ObstacleCount: 0,
            ObstacleSeed: 1, FactorySeed: 1, ItemFactorySeed: 1, Counts: new ScenarioCounts(0, 0, 0, 0, 0)),
        AssetRoots: Array.Empty<string>(),
        SaveNamespace: "tests.menu",
        MinEngineCapabilities: Array.Empty<string>());

    /// <summary>The mod with the repeated id at each of the paths, and one other mod.</summary>
    private sealed class Found(params string[] twinPaths) : IModDiscoverer
    {
        public static ModManifest Manifest(string id)
            => new() { Id = id, Name = id, Version = "1.0.0", HotReload = true };

        public ModDiscovery Discover()
        {
            var found = new List<DiscoveredModInfo> { new(Other, Manifest(Other)) };
            foreach (string path in twinPaths)
                found.Add(new DiscoveredModInfo(path, Manifest(Twin)));
            return ModDiscovery.Of(found);
        }
    }
}
