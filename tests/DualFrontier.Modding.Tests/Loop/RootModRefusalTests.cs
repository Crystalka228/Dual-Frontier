using System;
using System.IO;
using AwesomeAssertions;
using DualFrontier.Application.Bridge;
using DualFrontier.Application.Distribution;
using DualFrontier.Application.Loop;
using DualFrontier.Contracts.Distribution;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Interop;
using DualFrontier.Modding.Tests.Pipeline;
using Xunit;

namespace DualFrontier.Modding.Tests.Loop;

/// <summary>
/// A root mod that does not load ends the composition, whichever way it fails. The refusal must
/// name the mod, because it is all the operator of a broken distribution gets to see. Files that are missing
/// or do not fit are a start the folder does not allow; code of a mod that throws is a defect, and the host
/// must be able to tell the two apart by the type.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class RootModRefusalTests
{
    /// <summary>
    /// A loaded shared mod is not listed in the result either, so only the failure of the whole
    /// result separates one that did not load from one that did.
    /// </summary>
    [Fact]
    public void ASharedRootModThatDoesNotLoad_IsFatal()
    {
        using var distribution = new TemporaryMods(EngineComposer.ModsDirectoryName);
        distribution.Write("tests.root.shared", "shared");

        Action compose = () => Compose(distribution, "tests.root.shared", new ScenarioCounts(0, 0, 0, 0, 0));

        compose.Should().Throw<CannotStartException>()
            .WithMessage("the game is damaged: its mods cannot be loaded*")
            .WithMessage("*tests.root.shared*")
            .WithMessage("*Failed to load shared mod*");
    }

    [Fact]
    public void ARootModWhoseSeederThrows_IsFatal()
    {
        using var distribution = new TemporaryMods(EngineComposer.ModsDirectoryName);
        distribution.CopyFixture("DualFrontier.Mod.Vanilla.Scenario");

        Action compose = () => Compose(distribution, "dualfrontier.vanilla.scenario", new ScenarioCounts(20, 0, 0, 0, 0));

        compose.Should().Throw<InvalidOperationException>()
            .WithMessage("*dualfrontier.vanilla.scenario*")
            .WithMessage("*20 colonists*");
    }

    [Fact]
    public void ARootModWhoseConstructorThrows_IsADefect()
    {
        using var distribution = new TemporaryMods(EngineComposer.ModsDirectoryName);
        string directory = distribution.Write(
            "tests.root.throwing", "regular", "Throwing.dll", typeof(ModThatCannotBeConstructed).FullName!);
        File.Copy(typeof(ModThatCannotBeConstructed).Assembly.Location, Path.Combine(directory, "Throwing.dll"));

        Action compose = () => Compose(distribution, "tests.root.throwing", new ScenarioCounts(0, 0, 0, 0, 0));

        compose.Should().Throw<InvalidOperationException>().WithMessage("*tests.root.throwing*");
    }

    private static void Compose(TemporaryMods distribution, string rootMod, ScenarioCounts counts)
    {
        var manifest = new DistributionManifest(
            ManifestVersion: DistributionManifest.SupportedVersion,
            Product: new ProductInfo("tests.root", "Root Refusal", "1.0.0"),
            RootMods: new[] { rootMod },
            Scenario: new ScenarioConfig(
                Id: "no-room", WorldSeed: 0, MapWidth: 4, MapHeight: 4, ObstacleCount: 400,
                ObstacleSeed: 1, FactorySeed: 1, ItemFactorySeed: 1, Counts: counts),
            AssetRoots: Array.Empty<string>(),
            SaveNamespace: "tests.root",
            MinEngineCapabilities: Array.Empty<string>());

        using EngineSession session = EngineComposer.CreateSession(
            new PresentationBridge(), manifest, Path.GetDirectoryName(distribution.Root)!);
    }

    public sealed class ModThatCannotBeConstructed : IMod
    {
        public ModThatCannotBeConstructed() => throw new InvalidOperationException("the constructor of the mod threw");

        public void Initialize(IModApi api) { }

        public void Unload() { }
    }
}
