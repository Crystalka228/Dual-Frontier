using System;
using System.Collections.Generic;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Sdk;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// The queue of world seeders. A mod queues its seeder in <c>Initialize</c>, before the stages that
/// can still refuse the batch, so a refused mod must take its seeder with it: otherwise the next
/// apply that succeeds would run code the host has refused.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class PendingSeederRollbackTests
{
    private static Action<ISystemContext> Noop => _ => { };

    [Fact]
    public void ARefusedBatchTakesItsQueuedSeederWithIt()
    {
        using var h = new ApplyHarness();
        bool ran = false;
        string refused = h.Add("tests.seeder.refused", api =>
        {
            api.RegisterWorldSeeder(_ => ran = true);
            throw new InvalidOperationException("deliberate Initialize failure");
        });
        h.Apply(refused).Success.Should().BeFalse();

        h.Apply(h.Add("tests.seeder.good", _ => { })).Success.Should().BeTrue();

        ran.Should().BeFalse("a refused mod must not seed the world at somebody else's apply");
    }

    [Fact]
    public void UnloadingOneModDropsOnlyItsOwnSeeder()
    {
        var registry = new ModRegistry();
        registry.RegisterWorldSeeder("mod.leaving", Noop);
        registry.RegisterWorldSeeder("mod.staying", Noop);

        registry.RemoveMod("mod.leaving");

        IReadOnlyList<(string ModId, Action<ISystemContext> Seed)> remaining =
            registry.TakePendingSeeders();

        remaining.Should().ContainSingle("the seeder of the other mod is still owed");
        remaining[0].ModId.Should().Be("mod.staying");
    }

    /// <summary>A seeder that is handed out twice would seed a live world again.</summary>
    [Fact]
    public void TheQueueIsDrainedOnce()
    {
        var registry = new ModRegistry();
        registry.RegisterWorldSeeder("mod.good", Noop);

        registry.TakePendingSeeders().Should().ContainSingle();
        registry.TakePendingSeeders().Should().BeEmpty();
    }
}
