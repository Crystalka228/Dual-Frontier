using System;
using System.Runtime.CompilerServices;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Components.Pawn;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Distribution;
using DualFrontier.Core.Bus;
using DualFrontier.Core.ECS;
using DualFrontier.Events.Pawn;
using DualFrontier.Modding.Tests.Pipeline;
using Xunit;

namespace DualFrontier.Modding.Tests.Vanilla;

/// <summary>
/// The scenario mod at fault leaves in the middle of a game, and the menu goes on without it. Its systems subscribe
/// past the API of the mod, so the bus is the only one that knows their handlers (MOD_OS_ARCHITECTURE section 9.4,
/// the unload chain).
/// </summary>
[Collection("GameLoopSerial")]
public sealed class ScenarioUnloadTests : IDisposable
{
    private const string Scenario = "dualfrontier.vanilla.scenario";

    private readonly ScenarioHarness _h = new(new ScenarioConfig(
        Id: "unload", WorldSeed: 0, MapWidth: 40, MapHeight: 40, ObstacleCount: 20, ObstacleSeed: 42,
        FactorySeed: 42, ItemFactorySeed: 43, Counts: new ScenarioCounts(6, 4, 3, 2, 1)));

    public void Dispose() => _h.Dispose();

    [Fact]
    public void AScenarioAtFault_LeavesNoHandlerAndNoMemory_AndNoFaultComesAfterIt()
    {
        WeakReference context = Play();
        ModFaultHandler faults = _h.Pipeline.GetFaultHandlerForTests();
        ((IModFaultSink)_h.Scheduler).ReportFault(Faults.Report(Scenario, "deliberate fault"));
        var controller = new ModMenuController(_h.Pipeline, new DefaultModDiscoverer("nowhere"));
        controller.BeginEditing();

        CommitResult result = controller.Commit();

        result.UnloadedAtFault.Should().Equal(Scenario);
        result.Warnings.Should().BeEmpty("its memory came back within the commit");
        context.IsAlive.Should().BeFalse();

        // An event that every colonist reacts to, while nobody is there who could.
        ModFault left = faults.GetLastFault(Scenario)!;
        EntityId pawn = ScenarioHarness.Ids<IdentityComponent>(_h.World)[0];
        _h.Services.Pawns.Publish(new PawnConsumeFinishedEvent { PawnId = pawn });
        _h.Services.Pawns.Publish(new PawnSleepFinishedEvent { PawnId = pawn });
        for (int i = 0; i < 5; i++)
            _h.Scheduler.ExecuteTick(1f / 30f);

        ((IGameServices)_h.Services).DropHandlersOf(Scenario).Should().Be(0);
        faults.ReadFaults().Should().Equal(left);
    }

    /// <summary>Otherwise the other case would find no handler because there never was one.</summary>
    [Fact]
    public void TheScenarioThatRuns_HasHandlersOnTheBus()
    {
        Play();

        ((IGameServices)_h.Services).DropHandlersOf(Scenario).Should().BeGreaterThan(0);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private WeakReference Play()
    {
        PipelineResult result = _h.Apply();
        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
        for (int i = 0; i < 30; i++)
            _h.Scheduler.ExecuteTick(1f / 30f);
        return new WeakReference(_h.Pipeline.GetActiveModForTests(Scenario)!.Context);
    }
}
