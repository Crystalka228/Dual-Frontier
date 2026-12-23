using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DualFrontier.Application.Modding;
using DualFrontier.Modding.Tests.Pipeline;
using DualFrontier.Modding.Tests.Sharing;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Vanilla;

/// <summary>
/// The vanilla slices load as an installation loads them: from their deployed output, through a whole
/// pipeline. They have no mechanics; each announces to the shared vendor what it will own.
/// </summary>
public sealed class VanillaSliceLoadTests : IDisposable
{
    /// <summary>The shared vendor. Its directory has the name of its assembly, which is its mod id.</summary>
    private static string CorePath => TestModPaths.Of("dualfrontier.vanilla.core");

    private static readonly string[] SliceDirs =
    {
        "DualFrontier.Mod.Vanilla.World",
        "DualFrontier.Mod.Vanilla.Pawn",
        "DualFrontier.Mod.Vanilla.Inventory",
        "DualFrontier.Mod.Vanilla.Combat",
        "DualFrontier.Mod.Vanilla.Magic",
    };

    private static readonly string[] SliceIds =
    {
        "dualfrontier.vanilla.world",
        "dualfrontier.vanilla.pawn",
        "dualfrontier.vanilla.inventory",
        "dualfrontier.vanilla.combat",
        "dualfrontier.vanilla.magic",
    };

    private readonly ApplyHarness _harness = new();

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void TheSixVanillaSlices_LoadThroughTheRealPipeline()
    {
        var paths = new List<string> { CorePath };
        foreach (string dir in SliceDirs)
            paths.Add(TestModPaths.Of(dir));

        PipelineResult result = _harness.Pipeline.Apply(paths);

        result.Success.Should().BeTrue(
            "the whole vanilla slice set must load as a batch. Failures: " +
            string.Join("; ", result.Errors.Select(e => e.Kind + ":" + e.Message)));

        // Success is the proof of the type identity as well: each slice calls the shared vendor with a type of the
        // vendor, and with two copies of either assembly that call would fail.
        foreach (string id in SliceIds)
            result.LoadedModIds.Should().Contain(id, "every vanilla slice must be reported loaded");
    }

    [Fact]
    public void TheSharedVendor_IsNotReportedAsLoaded_BecauseLoadedModIdsCoversRegularModsOnly()
    {
        var paths = new List<string> { CorePath };
        foreach (string dir in SliceDirs)
            paths.Add(TestModPaths.Of(dir));

        PipelineResult result = _harness.Pipeline.Apply(paths);

        result.Success.Should().BeTrue();
        result.LoadedModIds.Should().NotContain("dualfrontier.vanilla.core",
            "PipelineResult.LoadedModIds is built from the REGULAR mod list only — shared mods " +
            "are tracked separately and have no accessor. This is pinned deliberately: a boot " +
            "loader that verifies 'every requested root mod appears in LoadedModIds' would " +
            "falsely fail on any shared root mod, so the property must be visible, not folded " +
            "into a passing assertion elsewhere");
    }

    [Fact]
    public void TheSharedVendorAssembly_IsNamedForItsModId_SoModLoaderCanResolveIt()
    {
        // A shared mod has no entryAssembly in its manifest, so ModLoader derives the file name from the id.
        string expected = Path.Combine(CorePath, "dualfrontier.vanilla.core.dll");

        File.Exists(expected).Should().BeTrue(
            $"the shared vendor's assembly must be named for its mod id so ModLoader resolves it: {expected}");
    }

    [Theory]
    [InlineData("dualfrontier.vanilla.core")]
    [InlineData("DualFrontier.Mod.Vanilla.World")]
    [InlineData("DualFrontier.Mod.Vanilla.Pawn")]
    [InlineData("DualFrontier.Mod.Vanilla.Inventory")]
    [InlineData("DualFrontier.Mod.Vanilla.Combat")]
    [InlineData("DualFrontier.Mod.Vanilla.Magic")]
    public void EveryDeployedSliceCarriesItsAssemblyAndManifestAndNothingElse(string deployedDir)
    {
        // The copy rule of the deployment is what is pinned. That a project does not copy Contracts beside its mod
        // cannot be seen here: the deployment takes two files, whatever the output directory holds.
        string dir = TestModPaths.Of(deployedDir);
        Directory.Exists(dir).Should().BeTrue($"the slice must be deployed: {dir}");

        string[] files = Directory.GetFiles(dir, "*", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName)
            .Where(n => n is not null)
            .Select(n => n!)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();

        files.Should().BeEquivalentTo(
            new[] { deployedDir + ".dll", "mod.manifest.json" },
            "a deployed mod is its assembly and its manifest -- nothing else. Widening this set " +
            "would put engine assemblies beside the mod, which is inert only for as long as " +
            "ModLoadContext refuses to probe the mod directory");
    }
}
