using System;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Modding.Tests.Menu;
using DualFrontier.Modding.Tests.Sharing;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// <see cref="ModIntegrationPipeline.StampOf"/> tells which files the active mods run from.
/// </summary>
// The unload calls a native primitive that is one for the process and refuses concurrent callers, so
// the suites that unload mods run one after the other.
[Collection("GameLoopSerial")]
public sealed class PipelineStampOfTests
{
    private const string Regular = "tests.stamp.regular";
    private const string Shared = "tests.stamp.shared";

    [Fact]
    public void AnActiveMod_HasTheStampOfItsLoad_WhateverItsKind()
    {
        using var mods = new DiskMenu();
        mods.Start(MenuHarness.Manifest(Shared, kind: ModKind.Shared), MenuHarness.Manifest(Regular));

        mods.Engine.Pipeline.StampOf(Regular).Should().NotBeNull()
            .And.BeSameAs(mods.Engine.Loader.TryGetLoaded(Regular)!.Files);
        mods.Engine.Pipeline.StampOf(Shared).Should().NotBeNull()
            .And.BeSameAs(mods.Engine.Loader.TryGetLoadedShared(Shared)!.Files);
    }

    [Fact]
    public void AModThatHasLeft_HasNone()
    {
        using var mods = new DiskMenu();
        mods.Start(MenuHarness.Manifest(Regular));

        mods.Engine.Pipeline.UnloadMod(Regular);

        mods.Engine.Pipeline.StampOf(Regular).Should().BeNull();
    }

    /// <summary>The loader still holds such a mod, but nothing runs with it.</summary>
    [Fact]
    public void ASharedModOfARefusedBatch_HasNone()
    {
        using var h = new ApplyHarness();
        h.Apply(TestModPaths.BadSharedModWithIMod).Success.Should().BeFalse();
        h.Loader.TryGetLoadedShared("tests.bad.shared")!.Files.Should().NotBeNull();

        h.Pipeline.StampOf("tests.bad.shared").Should().BeNull();
    }

    [Fact]
    public void AModBuiltInMemory_AndAnIdThatNobodyHas_HaveNone()
    {
        using var h = new ApplyHarness();
        h.Apply(h.Add(Regular, _ => { })).Success.Should().BeTrue();

        h.Pipeline.StampOf(Regular).Should().BeNull();
        h.Pipeline.StampOf("tests.stamp.nobody").Should().BeNull();
        Action withoutAnId = () => h.Pipeline.StampOf(null!);
        withoutAnId.Should().Throw<ArgumentNullException>();
    }
}
