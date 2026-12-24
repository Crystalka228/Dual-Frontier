using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Modding.Tests.Sharing;
using DualFrontier.Modding.Tests.Weather;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// Every way in which two mods can meet under one id (MOD_OS_ARCHITECTURE section 1.5, one mod per
/// id). The capability ledger knows an owner by the id alone, so the second mod is refused before it
/// has an entry there: its discard would take the first one's entries.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class OneModPerIdTests
{
    private const string VendorId = "dualfrontier.weather.contracts";
    private const string SharedEventsId = "tests.shared.events";
    private const string RefusedVendorId = "tests.bad.shared";
    private const string SameId = "tests.id.same";

    [Fact]
    public void ARegularMod_CannotTakeTheIdOfAnActiveSharedMod()
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        MustApply(h, WeatherHarness.ContractsPath);
        IReadOnlyList<string> tokens = Tokens(h);
        tokens.Should().NotBeEmpty("the vendor must own something for this to mean anything");
        string namesake = RegularOnDisk(mods, VendorId);

        PipelineResult result = h.Apply(namesake);

        result.Success.Should().BeFalse();
        result.FailedModIds.Should().Equal(namesake);
        ApplyHarness.Describe(result).Should().Contain(VendorId).And.Contain("restarted");
        Tokens(h).Should().Equal(tokens);
    }

    /// <summary>
    /// The weather mod publishes an event that the vendor owns, so it faults as soon as the vendor
    /// has lost its entry. The weather changes within the ticks below.
    /// </summary>
    [Fact]
    public void ARefusedNamesake_LeavesTheUsersOfTheSharedModRunning()
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        MustApply(h, WeatherHarness.ContractsPath, WeatherHarness.WeatherPath);

        h.Apply(
            RegularOnDisk(mods, VendorId),
            h.Add("tests.id.failing", _ => throw new InvalidOperationException("deliberate failure")))
            .Success.Should().BeFalse();
        for (int i = 0; i < 4000; i++)
            h.Tick();

        h.Pipeline.GetFaultHandlerForTests().GetFaultedMods().Should().BeEmpty();
    }

    [Fact]
    public void ARegularMod_CannotTakeTheIdOfAResidentSharedModThatWasRefused()
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        h.Apply(TestModPaths.BadSharedModWithIMod).Success.Should().BeFalse();

        PipelineResult result = h.Apply(RegularOnDisk(mods, RefusedVendorId));

        result.Success.Should().BeFalse();
        ApplyHarness.Describe(result).Should().Contain("restarted");
    }

    /// <summary>
    /// The refusal of a shared mod with an entry point advises the author to make it a regular one.
    /// The files are the same then, and the id is still taken until a restart.
    /// </summary>
    [Fact]
    public void ARefusedSharedMod_ThatIsMadeRegularInPlace_WaitsForARestart()
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        string path = mods.CopyFixture(RefusedVendorId);
        h.Apply(path).Success.Should().BeFalse();
        mods.Write(RefusedVendorId, "regular", RefusedVendorId + ".dll");

        PipelineResult result = h.Apply(path);

        result.Success.Should().BeFalse();
        ApplyHarness.Describe(result).Should().Contain("restarted");
    }

    [Fact]
    public void ASharedMod_CannotTakeTheIdOfAnActiveRegularMod_UntilThatIsUnloaded()
    {
        using var h = new ApplyHarness();
        MustApply(h, h.Add(SharedEventsId, _ => { }));

        PipelineResult result = h.Apply(TestModPaths.SharedEvents);

        result.Success.Should().BeFalse();
        ApplyHarness.Describe(result).Should().Contain("already loaded");
        h.ActiveIds().Should().Equal(SharedEventsId);
        h.Loader.TryGetLoadedShared(SharedEventsId).Should().BeNull(
            "a shared mod that got in would hold the id for the rest of the session");

        h.Pipeline.UnloadMod(SharedEventsId);
        MustApply(h, TestModPaths.SharedEvents);
    }

    /// <summary>
    /// The one that holds the id leaves with the same change. For a regular mod that is an exchange, and a shared one
    /// has the id for the rest of the session then.
    /// </summary>
    [Theory]
    [InlineData("regular")]
    [InlineData("shared")]
    public void AModOfEitherKind_TakesTheIdOfARegularModThatLeavesWithTheChange(string kind)
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        MustApply(h, h.Add(SharedEventsId, _ => { }));
        int before = h.Pipeline.GetActiveModForTests(SharedEventsId)!.Load;

        PipelineResult result = h.Exchange([OnDisk(mods, kind)], SharedEventsId);

        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
        bool isShared = kind == "shared";
        (h.Loader.TryGetLoadedShared(SharedEventsId) is not null).Should().Be(isShared);
        LoadedMod? regular = h.Pipeline.GetActiveModForTests(SharedEventsId);
        (regular is null).Should().Be(isShared);
        if (!isShared)
            regular!.Load.Should().NotBe(before, "it is another load of the mod");
    }

    [Fact]
    public void ARegularMod_CannotTakeTheIdOfAnActiveRegularMod()
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        MustApply(h, h.Add(SameId, _ => { }));

        PipelineResult result = h.Apply(RegularOnDisk(mods, SameId));

        result.Success.Should().BeFalse();
        ApplyHarness.Describe(result).Should().Contain("already loaded");
        h.ActiveIds().Should().Equal(SameId);
        h.Loader.GetLoaded().Should().Equal(SameId);
    }

    [Fact]
    public void ASharedModNamedAgain_IsReused_ButOneFromAnotherDirectoryIsRefused()
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        MustApply(h, TestModPaths.SharedEvents);
        LoadedSharedMod resident = h.Loader.TryGetLoadedShared(SharedEventsId)!;

        MustApply(h, TestModPaths.SharedEvents + System.IO.Path.DirectorySeparatorChar);
        h.Loader.TryGetLoadedShared(SharedEventsId).Should().BeSameAs(resident);

        PipelineResult other = h.Apply(mods.CopyFixture(SharedEventsId));
        other.Success.Should().BeFalse("its types would silently be those of the first one");
        ApplyHarness.Describe(other).Should().Contain(System.IO.Path.Combine(TestModPaths.SharedEvents, SharedEventsId + ".dll"));
    }

    /// <summary>Which of the two comes first makes no difference: neither gets in.</summary>
    [Theory]
    [InlineData("regular", "regular")]
    [InlineData("regular", "shared")]
    [InlineData("shared", "regular")]
    [InlineData("shared", "shared")]
    public void TwoModsWithOneId_InOneBatch_AreRefused(string firstKind, string secondKind)
    {
        using var h = new ApplyHarness();
        using var here = new TemporaryMods();
        using var there = new TemporaryMods();
        string first = OnDisk(here, firstKind);
        string second = OnDisk(there, secondKind);

        PipelineResult result = h.Apply(first, second);

        result.Success.Should().BeFalse();
        ApplyHarness.Describe(result).Should().Contain(first).And.Contain(second);
        result.FailedModIds.Should().Equal(SharedEventsId, second);
        h.Loader.GetLoaded().Should().BeEmpty();
        h.ActiveIds().Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AModTheLoaderHoldsAndANamesakeOnDisk_InOneBatch_AreRefused(bool heldFirst)
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        string held = h.Add(SameId, _ => { });
        string onDisk = RegularOnDisk(mods, SameId);

        PipelineResult result = heldFirst ? h.Apply(held, onDisk) : h.Apply(onDisk, held);

        result.Success.Should().BeFalse();
        h.ActiveIds().Should().BeEmpty();
    }

    /// <summary>Taken in twice, the mod would be initialized twice.</summary>
    [Fact]
    public void OneMod_NamedTwiceInABatch_IsRefused()
    {
        using var h = new ApplyHarness();
        int initialized = 0;
        string path = h.Add(SameId, _ => initialized++);

        h.Apply(path, path).Success.Should().BeFalse();

        initialized.Should().Be(0);
    }

    private static string OnDisk(TemporaryMods mods, string kind)
        => kind == "shared" ? mods.CopyFixture(SharedEventsId) : RegularOnDisk(mods, SharedEventsId);

    private static string RegularOnDisk(TemporaryMods mods, string id)
    {
        const string fixture = "Fixture.RegularMod_DependedOn";
        string path = mods.Write(id, "regular", fixture + ".dll", fixture + ".DependedOnMod");
        TemporaryMods.CopyFixtureFiles(fixture, path, withManifest: false);
        return path;
    }

    private static void MustApply(ApplyHarness h, params string[] paths)
    {
        PipelineResult result = h.Apply(paths);
        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
    }

    private static IReadOnlyList<string> Tokens(ApplyHarness h)
        => h.Pipeline.GetKernelCapabilitiesForTests().Capabilities
            .OrderBy(t => t, StringComparer.Ordinal).ToList();

    [Fact]
    public void AReusedSharedMod_IsJudgedByTheManifestOfItsLoad()
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        string directory = mods.CopyFixture("tests.shared.events");
        h.Apply(directory).Success.Should().BeTrue();

        WriteSharedManifest(directory, "\"dependencies\":[{\"id\":\"tests.absent\"}]");

        h.Apply(directory).Success.Should().BeTrue("what changed on disk counts after a restart");
    }

    [Fact]
    public void ASharedModThatItsManifestRefuses_IsNotLoaded_SoAMendedFileIsEnough()
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        string directory = mods.CopyFixture("tests.shared.events");
        WriteSharedManifest(directory, "\"dependencies\":[{\"id\":\"tests.absent\"}]");
        h.Apply(directory).Success.Should().BeFalse();

        WriteSharedManifest(directory);

        MustApply(h, directory);
    }

    /// <summary>The batch was refused after the load, and the shared mod stays loaded with the manifest it came with.</summary>
    [Fact]
    public void ASharedModOfARefusedBatch_IsJudgedByTheManifestOfItsLoad()
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        string directory = mods.CopyFixture("tests.shared.events");
        h.Apply(directory, h.Add("tests.failing", _ => throw new InvalidOperationException("deliberate failure")))
            .Success.Should().BeFalse();

        WriteSharedManifest(directory, "\"dependencies\":[{\"id\":\"tests.absent\"}]");

        MustApply(h, directory);
    }

    [Fact]
    public void TheApiVersionOfASharedMod_IsChecked()
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        string directory = mods.CopyFixture("tests.shared.events");
        WriteSharedManifest(directory, "\"apiVersion\":\"^99.0.0\"");

        PipelineResult result = h.Apply(directory);

        result.Success.Should().BeFalse();
        result.Errors.Should().ContainSingle().Which.Kind.Should().Be(ValidationErrorKind.IncompatibleVersion);
    }

    private static void WriteSharedManifest(string directory, string more = "")
        => TestManifest.Write(directory, "tests.shared.events", "shared", more: more);
}
