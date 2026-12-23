using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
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

namespace DualFrontier.Modding.Tests.Loop;

/// <summary>
/// A root mod that does not load ends the composition, whichever way it fails. The refusal must
/// name the mod, because it is all the operator of a broken distribution gets to see. Files that are missing,
/// unreadable or of the wrong version are a start the folder does not allow. Whatever else keeps a mod from
/// loading is a defect, and the host tells the two apart by the type.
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

    [Theory]
    [InlineData("of a version that does not fit", "tests.regular.badapi", "Fixture.RegularMod_BadApiVersion")]
    [InlineData("a dependency that is absent", "tests.regular.missreq", "Fixture.RegularMod_MissingRequired")]
    [InlineData(
        "a dependency of another version", "tests.regular.depsbadver",
        "Fixture.RegularMod_DependedOn", "Fixture.RegularMod_DepsBadVersion")]
    public void AModThatDoesNotFitTheOthers_IsAStartTheFolderDoesNotAllow(
        string what, string named, params string[] fixtures)
        => Refusal(fixtures).Should().BeOfType<CannotStartException>(what)
            .Which.Message.Should().StartWith("the game is damaged: its mods cannot be loaded").And.Contain(named);

    [Theory]
    [InlineData("mods in a circle", "CyclicDependency", "Fixture.RegularMod_CyclicA", "Fixture.RegularMod_CyclicB")]
    [InlineData("an event in a regular mod", "ContractTypeInRegularMod", "Fixture.BadRegularMod")]
    [InlineData("a replaced system that does not exist", "UnknownSystemReplacement", "Fixture.RegularMod_ReplacesUnknown")]
    [InlineData("a shared mod with code to run", "SharedModWithEntryPoint", "tests.bad.shared")]
    public void AModWhoseFilesAreAllRight_IsADefectWhenItIsRefused(string what, string kind, params string[] fixtures)
        => Refusal(fixtures).Should().BeOfType<InvalidOperationException>(what).Which.Message.Should().Contain(kind);

    [Theory]
    [InlineData(typeof(ModThatCannotBeConstructed), "InvalidOperationException: the constructor of the mod threw")]
    [InlineData(typeof(ModWithAPrivateConstructor), "constructor")]
    [InlineData(typeof(NoMod), "IMod")]
    public void AModWhoseCodeCannotBeUsed_IsADefect(Type entry, string says)
    {
        using var distribution = new TemporaryMods(EngineComposer.ModsDirectoryName);
        string directory = distribution.Write("tests.root.faulty", "regular", "Faulty.dll", entry.FullName!);
        File.Copy(entry.Assembly.Location, Path.Combine(directory, "Faulty.dll"));

        Action compose = () => Compose(distribution, "tests.root.faulty", new ScenarioCounts(0, 0, 0, 0, 0));

        compose.Should().Throw<InvalidOperationException>().WithMessage($"*defect*tests.root.faulty*{says}*");
    }

    [Theory]
    [InlineData("")]
    [InlineData("noise in place of an assembly")]
    public void AModFileThatIsNoAssembly_IsAStartTheFolderDoesNotAllow(string content)
    {
        using var distribution = new TemporaryMods(EngineComposer.ModsDirectoryName);
        string directory = distribution.Write("tests.root.noise", "regular");
        File.WriteAllText(Path.Combine(directory, "tests.root.noise.dll"), content);

        Action compose = () => Compose(distribution, "tests.root.noise", new ScenarioCounts(0, 0, 0, 0, 0));

        compose.Should().Throw<CannotStartException>().WithMessage("*tests.root.noise.dll*");
    }

    /// <summary>
    /// A mod can lack something because the file of another is gone, so a broken file outweighs what follows
    /// from it; the message still holds both.
    /// </summary>
    [Fact]
    public void ABrokenFileBesideADefect_IsAStartTheFolderDoesNotAllow_AndBothAreNamed()
    {
        using var distribution = new TemporaryMods(EngineComposer.ModsDirectoryName);
        distribution.Write("tests.root.gone", "regular");
        distribution.CopyFixture("Fixture.RegularMod_ReplacesUnknown");

        Action compose = () => Compose(
            distribution, ["tests.root.gone", "tests.regular.replacesunknown"], new ScenarioCounts(0, 0, 0, 0, 0));

        compose.Should().Throw<CannotStartException>().WithMessage("*tests.root.gone.dll*UnknownSystemReplacement*");
    }

    [UnprivilegedUnixFact]
    [UnsupportedOSPlatform("windows")]
    public void AModsFolderThatMayNotBeRead_IsAStartTheFolderDoesNotAllow()
    {
        using var distribution = new TemporaryMods(EngineComposer.ModsDirectoryName);
        UnixFileMode before = File.GetUnixFileMode(distribution.Root);
        File.SetUnixFileMode(distribution.Root, UnixFileMode.None);
        try
        {
            Action compose = () => Compose(distribution, "tests.root.any", new ScenarioCounts(0, 0, 0, 0, 0));

            compose.Should().Throw<CannotStartException>()
                .WithMessage($"the folder of the mods '{distribution.Root}' cannot be read*; check that you may read*");
        }
        finally
        {
            File.SetUnixFileMode(distribution.Root, before);
        }
    }

    /// <summary>
    /// The host writes the refusal in the filter of its catch. The shutdown of the unfinished session can
    /// end the process or throw, so it must not begin before that.
    /// </summary>
    [Fact]
    public void TheCallerHearsWhy_BeforeTheSessionIsReleased()
    {
        using var distribution = new TemporaryMods(EngineComposer.ModsDirectoryName);
        var order = new List<string>();
        var hooks = new ShutdownTransactionHooks { OnStep = step => order.Add(step.ToString()) };

        try
        {
            Compose(distribution, ["tests.root.absent"], new ScenarioCounts(0, 0, 0, 0, 0), hooks);
        }
        catch (CannotStartException refusal) when (Heard(refusal))
        {
        }

        order.Should().HaveCountGreaterThan(1);
        order[0].Should().Be("heard");

        bool Heard(CannotStartException refusal)
        {
            order.Add("heard");
            return refusal.Message.Length > 0;
        }
    }

    private static Exception Refusal(string[] fixtures)
    {
        using var distribution = new TemporaryMods(EngineComposer.ModsDirectoryName);
        foreach (string fixture in fixtures)
            distribution.CopyFixture(fixture);
        string[] ids = new DefaultModDiscoverer(distribution.Root).Discover().Mods.Select(m => m.Manifest.Id).ToArray();
        ids.Should().HaveSameCount(fixtures);

        Action compose = () => Compose(distribution, ids, new ScenarioCounts(0, 0, 0, 0, 0));
        return compose.Should().Throw<Exception>().Which;
    }

    private static void Compose(TemporaryMods distribution, string rootMod, ScenarioCounts counts)
        => Compose(distribution, [rootMod], counts);

    private static void Compose(
        TemporaryMods distribution, string[] rootMods, ScenarioCounts counts, ShutdownTransactionHooks? hooks = null)
    {
        var manifest = new DistributionManifest(
            ManifestVersion: DistributionManifest.SupportedVersion,
            Product: new ProductInfo("tests.root", "Root Refusal", "1.0.0"),
            RootMods: rootMods,
            Scenario: new ScenarioConfig(
                Id: "no-room", WorldSeed: 0, MapWidth: 4, MapHeight: 4, ObstacleCount: 400,
                ObstacleSeed: 1, FactorySeed: 1, ItemFactorySeed: 1, Counts: counts),
            AssetRoots: Array.Empty<string>(),
            SaveNamespace: "tests.root",
            MinEngineCapabilities: Array.Empty<string>());

        using EngineSession session = EngineComposer.CreateSession(
            new PresentationBridge(), manifest, Path.GetDirectoryName(distribution.Root)!, hooks);
    }

    public sealed class NoMod
    {
    }

    public sealed class ModWithAPrivateConstructor : IMod
    {
        private ModWithAPrivateConstructor() { }

        public void Initialize(IModApi api) { }

        public void Unload() { }
    }

    public sealed class ModThatCannotBeConstructed : IMod
    {
        public ModThatCannotBeConstructed() => throw new InvalidOperationException("the constructor of the mod threw");

        public void Initialize(IModApi api) { }

        public void Unload() { }
    }
}
