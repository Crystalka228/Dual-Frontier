using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using DualFrontier.Application.Bridge;
using DualFrontier.Application.Distribution;
using DualFrontier.Application.Loop;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Distribution;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Bus;
using DualFrontier.Core.Diagnostics;
using DualFrontier.Core.Interop;
using DualFrontier.Modding.Tests.Menu;
using DualFrontier.Modding.Tests.Pipeline;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Loop;

/// <summary>
/// EQ_A2 C5 — behavioral coverage of the EngineSession world-shutdown transaction
/// (RESOURCE_OWNERSHIP_AND_LIFETIME §4.4 / CONCURRENCY_AND_MEMORY_MODEL §6.2 /
/// ENGINE_LIFECYCLE_AND_TRANSACTIONS §2.6; seats К-L20). Constructs a real session via
/// <see cref="EngineComposer.CreateSession"/> and drives Dispose through the
/// <see cref="ShutdownTransactionHooks"/> injection seam (deadline / sim-fence /
/// quiescence / abort / step recorder), so the teardown ORDER and the
/// abort-not-teardown path are asserted deterministically WITHOUT starting the sim
/// thread or terminating the host (the H-SEAM resolution).
///
/// <c>[Collection("GameLoopSerial")]</c>: each test builds a native world and
/// registers the process-global native scheduler, so they must not run concurrently
/// with each other or the sibling bootstrap suites (the F-10 device).
/// </summary>
[Collection("GameLoopSerial")]
public sealed class EngineSessionTransactionTests
{
    private const string HotReload = "\"hotReload\": true";

    /// <summary>
    /// Composes a session over an EMPTY root-mod set. The shutdown transaction is an engine
    /// concern -- the fence, the teardown order, the abort path -- and none of it depends on
    /// content, so declaring no mods keeps these tests about the transaction rather than about
    /// whatever a scenario happens to seed. The distribution root is the test binary's own
    /// directory; with no root mods declared the composer never reads from it.
    /// </summary>
    private static EngineSession NewSession(ShutdownTransactionHooks? hooks = null)
        => EngineComposer.CreateSession(
            new PresentationBridge(), EmptyDistribution.Manifest, AppContext.BaseDirectory, hooks);

    [Fact]
    public void Dispose_RunsTeardownStepsInReverseAcquisitionOrder()
    {
        // К-L20 falsifiability (b): a teardown-order assertion must fail if any step
        // runs before the fence passes. The fence passes vacuously here (loop never
        // started -> TryStop true; pipeline depth 0 -> quiescent), then teardown runs
        // in reverse acquisition order.
        var steps = new List<ShutdownStep>();
        EngineSession session = NewSession(new ShutdownTransactionHooks { OnStep = steps.Add });

        session.Dispose();

        steps.Should().Equal(
            ShutdownStep.FencePassed,
            ShutdownStep.DeferredDropped,
            ShutdownStep.ModsUnloaded,
            ShutdownStep.SharedModsReleased,
            ShutdownStep.NativeSchedulerCleared,
            ShutdownStep.NativeBusCleared,
            ShutdownStep.WorldDisposed);
    }

    [Fact]
    public void Dispose_RunsUnloadAllAndNativeBusClearExactlyOnce()
    {
        var steps = new List<ShutdownStep>();
        EngineSession session = NewSession(new ShutdownTransactionHooks { OnStep = steps.Add });

        session.Dispose();

        steps.Should().ContainSingle(s => s == ShutdownStep.ModsUnloaded,
            "UnloadAll (S4, its first production caller) runs exactly once per dispose");
        steps.Should().ContainSingle(s => s == ShutdownStep.NativeBusCleared,
            "df_bus_clear (S5) is present as a promoted production teardown step");
    }

    [Fact]
    public void Dispose_OnFenceTimeout_AbortsWithoutTeardown()
    {
        // К-L20 falsifiability (a): an injected fence timeout must produce
        // abort-not-teardown. SimFenceOverride simulates the bounded-join miss (D4);
        // OnAbort observes the abort so no Environment.FailFast fires.
        var steps = new List<ShutdownStep>();
        ShutdownAbortReport? abort = null;
        EngineSession session = NewSession(new ShutdownTransactionHooks
        {
            FenceDeadline = TimeSpan.FromMilliseconds(50),
            SimFenceOverride = _ => false,
            OnStep = steps.Add,
            OnAbort = r => abort = r,
        });

        session.Dispose();

        abort.Should().NotBeNull("a missed fence must abort the transaction");
        abort!.ThreadStopped.Should().BeFalse();
        steps.Should().Equal(ShutdownStep.Aborted);
        steps.Should().NotContain(ShutdownStep.WorldDisposed,
            "abort must NOT tear down native state under a possibly-live sim thread (leak-on-abort, D4)");
    }

    [Fact]
    public void Dispose_IsIdempotent_SecondCallIsNoOp()
    {
        var steps = new List<ShutdownStep>();
        EngineSession session = NewSession(new ShutdownTransactionHooks { OnStep = steps.Add });

        session.Dispose();
        int afterFirst = steps.Count;
        session.Dispose();

        steps.Count.Should().Be(afterFirst, "double-Dispose is a no-op");
        steps.Should().ContainSingle(s => s == ShutdownStep.WorldDisposed,
            "the world is disposed exactly once across repeated Dispose calls");
    }

    /// <summary>Whoever starts the next scene needs what the log says, and must not have to read it there.</summary>
    [Fact]
    public void Close_ReportsWhatTheClosingLineSays_AndGivesTheSameAnswerAgain()
    {
        using var game = new ScenesOnDisk();
        game.CopyTheWeather();
        var log = new StringWriter();
        EngineSession session = game.Start(
            new PresentationBridge(), [WeatherOnDisk.Weather],
            hooks: new ShutdownTransactionHooks { Log = new EngineLog(() => TextWriter.Null, () => log) });
        ServicesOf(session).Pawns.Publish(new Forgotten());
        WeakReference library = LibraryOf(session);

        SessionEnd end = session.Close();

        (end.DroppedEvents, end.UnloadedMods).Should().Be((1, 1));
        end.Warnings.Should().BeEmpty();
        end.ModsThatKeptTheirMemory.Should().BeEmpty();
        log.ToString().Should().Contain("session closed: 1 deferred event(s) dropped, 1 mod(s) unloaded, 0 warning(s).");
        session.Close().Should().BeSameAs(end);
        ModUnloadAssertions.AssertAlcReleasedWithin(library, context: "whoever still has the session holds no mod with it");
        GC.KeepAlive(session);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference LibraryOf(EngineSession session)
        => new(System.Linq.Enumerable.Single(ScenesOnDisk.SharedContextOf(session).Assemblies));

    /// <summary>
    /// The host still holds something of the mod, so its memory cannot come back. The session ends all the same, and
    /// names the mod.
    /// </summary>
    [Fact]
    public void Close_NamesAModThatKeptItsMemory()
    {
        using var game = new ScenesOnDisk();
        game.CopyFixture("Fixture.FaultyMod");
        var steps = new List<ShutdownStep>();
        EngineSession session = game.Start(
            new PresentationBridge(), ["tests.faulty"], hooks: new ShutdownTransactionHooks { OnStep = steps.Add });
        IMod held = ScenesOnDisk.InstanceOf(session, "tests.faulty");

        SessionEnd end = session.Close();

        end.ModsThatKeptTheirMemory.Should().Equal("tests.faulty");
        end.Warnings.Should().ContainSingle().Which.Kind.Should().Be(ValidationWarningKind.MemoryNotReleased);
        steps.Should().EndWith(ShutdownStep.WorldDisposed);
        GC.KeepAlive(held);
    }

    /// <summary>What has not ended must not look as if it had, whoever asks for the second time.</summary>
    [Fact]
    public void Close_AfterAStepThatThrew_ThrowsTheSameAgain()
    {
        var steps = new List<ShutdownStep>();
        EngineSession session = NewSession(new ShutdownTransactionHooks
        {
            OnStep = step =>
            {
                steps.Add(step);
                if (step == ShutdownStep.WorldDisposed)
                    throw new InvalidOperationException("the end went wrong");
            },
        });
        Action close = () => session.Close();

        InvalidOperationException first = close.Should().Throw<InvalidOperationException>().Which;
        int afterFirst = steps.Count;

        close.Should().Throw<InvalidOperationException>().Which.Should().BeSameAs(first);
        steps.Should().HaveCount(afterFirst, "no step runs twice");
    }

    /// <summary>
    /// The window closes while the menu waits for the memory of a mod that has left. Nobody waits for it any more, but
    /// one that keeps its memory is named all the same, and only that one.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Close_WhileTheMenuWaitsForMemory_NamesTheModThatKeepsIt(bool isKept)
    {
        using var game = new ScenesOnDisk();
        game.Write(
            ScenesOnDisk.GoodOne, typeof(ScenesOnDisk.QuietEntry), [typeof(ScenesOnDisk.BusySystem)], needs: null,
            more: HotReload);
        EngineSession session = game.Start(new PresentationBridge(), [ScenesOnDisk.GoodOne]);
        IMod? held = isKept ? ScenesOnDisk.InstanceOf(session, ScenesOnDisk.GoodOne) : null;
        CommitUntil(session, ModChangeStage.WaitingForMemory, ScenesOnDisk.GoodOne);

        SessionEnd end = session.Close();

        end.UnloadedMods.Should().Be(0);
        end.ModsThatKeptTheirMemory.Should().Equal(isKept ? [ScenesOnDisk.GoodOne] : []);
        GC.KeepAlive(held);
    }

    /// <summary>
    /// The commit has exchanged the mods and not released the old one yet. The native part of that asks whether the
    /// simulation is paused, and other code may have said that it is not.
    /// </summary>
    [Fact]
    public void Close_InTheMiddleOfAnExchange_ReleasesTheOldModWithThePauseSet()
    {
        using var game = new ScenesOnDisk();
        foreach (string modId in new[] { ScenesOnDisk.GoodOne, ScenesOnDisk.GoodTwo })
        {
            game.Write(
                modId, typeof(ScenesOnDisk.QuietEntry), [typeof(ScenesOnDisk.BusySystem)], needs: null, more: HotReload);
        }
        bool before = ModUnloadInterop.IsSimPaused();
        try
        {
            EngineSession session = game.Start(new PresentationBridge(), [ScenesOnDisk.GoodOne]);
            CommitUntil(session, ModChangeStage.Unloading, ScenesOnDisk.GoodOne, ScenesOnDisk.GoodTwo);
            ScenesOnDisk.RunningIn(session).Should().Equal(ScenesOnDisk.GoodTwo);
            ModUnloadInterop.SetSimPaused(false);

            SessionEnd end = session.Close();

            end.Warnings.Should().BeEmpty();
        }
        finally
        {
            ModUnloadInterop.SetSimPaused(before);
        }
    }

    /// <summary>The last code of a mod can be the first that needs a type of its library.</summary>
    [Fact]
    public void Close_LetsAModFindItsLibraryInItsLastCode()
    {
        using var game = new ScenesOnDisk();
        game.CopyTheWeather();
        game.Write(
            ScenesOnDisk.GoodOne, typeof(NeedsItsLibraryAtTheEnd), [], needs: WeatherOnDisk.Contracts);
        EngineSession session = game.Start(new PresentationBridge(), [ScenesOnDisk.GoodOne]);
        NeedsItsLibraryAtTheEnd.Found = 0;

        SessionEnd end = session.Close();

        end.Warnings.Should().BeEmpty();
        NeedsItsLibraryAtTheEnd.Found.Should().Be(1);
    }

    /// <summary>A mod can put a handler on the shared context, and what that throws costs memory and not the end.</summary>
    [Fact]
    public void Close_WhenTheSharedContextIsNotReleasedCleanly_WarnsAndGoesOn()
    {
        using var game = new ScenesOnDisk();
        game.CopyTheWeather();
        var steps = new List<ShutdownStep>();
        EngineSession session = game.Start(
            new PresentationBridge(), [WeatherOnDisk.Weather], hooks: new ShutdownTransactionHooks { OnStep = steps.Add });
        ScenesOnDisk.SharedContextOf(session).Unloading += _ => throw new InvalidOperationException("not so fast");

        SessionEnd end = session.Close();

        end.Warnings.Should().Contain(warning => warning.Message.Contains("not so fast"));
        steps.Should().EndWith(ShutdownStep.WorldDisposed);
    }

    [Fact]
    public void Dispose_AfterAMenuEditLeftThePipelineRunning_StillUnloads()
    {
        // A player who opens the mod menu and closes it again leaves the pipeline's running flag
        // set: ModMenuController resumes on both Commit and Cancel. UnloadAll refuses to run
        // while that flag is set, so before W4 disposing such a session threw out of S4 and the
        // world was never torn down. The fence above has already stopped the sim thread by then,
        // which is what makes the flag stale rather than meaningful.
        var steps = new List<ShutdownStep>();
        EngineSession session = NewSession(new ShutdownTransactionHooks { OnStep = steps.Add });
        session.Controller.BeginEditing();
        session.Controller.Cancel();

        Action dispose = () => session.Dispose();

        dispose.Should().NotThrow("shutdown does not depend on which menus the player opened");
        steps.Should().Contain(ShutdownStep.ModsUnloaded);
        steps.Should().Contain(ShutdownStep.WorldDisposed);
    }

    [Fact]
    public void Dispose_WhenCheckedDestroyReportsBusy_AbortsAfterFence()
    {
        // EQ_A3 / К-L20: a WORLD_BUSY refusal AFTER a passed fence is an invariant
        // violation -> abort-not-force with structured diagnostics (the counts).
        // Injected via WorldTeardownOverride so the route is asserted without a
        // real busy native world (the H-SEAM seam). OnAbort observes it so no
        // Environment.FailFast fires.
        var steps = new List<ShutdownStep>();
        ShutdownAbortReport? abort = null;
        EngineSession session = NewSession(new ShutdownTransactionHooks
        {
            WorldTeardownOverride = () => new WorldTeardownResult(Destroyed: false, ActiveSpans: 2, ActiveBatches: 1),
            OnStep = steps.Add,
            OnAbort = r => abort = r,
        });

        session.Dispose();

        steps.Should().Contain(ShutdownStep.FencePassed, "the fence passes before S7 runs");
        steps.Should().NotContain(ShutdownStep.WorldDisposed,
            "a busy checked-destroy refusal must NOT record a successful world disposal");
        steps.Should().Contain(ShutdownStep.Aborted);
        abort.Should().NotBeNull("a busy checked-destroy after the fence must abort the transaction");
        abort!.WorldBusy.Should().BeTrue();
        abort.ActiveSpans.Should().Be(2);
        abort.ActiveBatches.Should().Be(1);
    }

    private static GameServices ServicesOf(EngineSession session)
        => (GameServices)typeof(EngineSession).GetField("_services", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(session)!;

    /// <summary>Queued, and never delivered, because no phase follows.</summary>
    [Deferred]
    private sealed record Forgotten : IEvent;

    // Switches the mods and steps the commit until the given step is the next one.
    private static void CommitUntil(EngineSession session, ModChangeStage stage, params string[] toggled)
    {
        session.Controller.BeginEditing();
        foreach (string modId in toggled)
            session.Controller.Toggle(modId).Should().Be(ToggleResult.Toggled);
        session.Controller.BeginCommit().Should().BeTrue();
        for (int i = 0; i < 1000 && session.Controller.Progress?.Step.Stage != stage; i++)
        {
            Thread.Sleep(1);
            session.Controller.Update();
        }
        session.Controller.Progress!.Value.Step.Stage.Should().Be(stage);
    }

    public abstract class NeedsItsLibraryAtTheEnd : ScenesOnDisk.QuietEntry
    {
        internal static int Found { get; set; }

        public override void Unload()
        {
            StartWithChosenModsTests.EventOf(this);
            Found++;
        }
    }
}

/// <summary>
/// EQ_A2 C5 — the Degraded / EngineHealth surface (ENGINE_LIFECYCLE_AND_TRANSACTIONS
/// §4.1): a session-scoped annotation with structured reasons, a lifecycle event on
/// every entry/exit, and mod-id dedupe. <c>using</c> disposes each session cleanly
/// (fence passes vacuously; teardown runs).
/// </summary>
[Collection("GameLoopSerial")]
public sealed class EngineHealthTests
{
    private static EngineSession NewSession()
        => EngineComposer.CreateSession(
            new PresentationBridge(), EmptyDistribution.Manifest, AppContext.BaseDirectory);

    [Fact]
    public void Health_StartsNormal_ReportDegraded_EntersDegraded_AndEmitsEnteredEvent()
    {
        using EngineSession session = NewSession();
        var events = new List<EngineHealthChanged>();
        session.HealthChanged += events.Add;

        session.Health.Kind.Should().Be(EngineHealthKind.Normal);

        session.ReportDegraded(DegradedReason.ForQuarantinedMod("dualfrontier.example", tickId: 7));

        session.Health.Kind.Should().Be(EngineHealthKind.Degraded);
        session.Health.Reasons.Should().ContainSingle()
            .Which.ModId.Should().Be("dualfrontier.example");
        events.Should().ContainSingle();
        events[0].Entered.Should().BeTrue("the first reason crosses Normal -> Degraded");
        events[0].ResultingKind.Should().Be(EngineHealthKind.Degraded);
    }

    [Fact]
    public void ReportDegraded_DedupesByModId()
    {
        using EngineSession session = NewSession();

        session.ReportDegraded(DegradedReason.ForQuarantinedMod("mod.a", 1));
        session.ReportDegraded(DegradedReason.ForQuarantinedMod("mod.a", 2));

        session.Health.Reasons.Should().ContainSingle(
            "a mod contributes one Degraded reason however many of its systems fault");
    }

    [Fact]
    public void ClearDegradedForMod_ExitsToNormal_AndEmitsExitEvent()
    {
        using EngineSession session = NewSession();
        session.ReportDegraded(DegradedReason.ForQuarantinedMod("mod.a", 1));
        var events = new List<EngineHealthChanged>();
        session.HealthChanged += events.Add;

        session.ClearDegradedForMod("mod.a");

        session.Health.Kind.Should().Be(EngineHealthKind.Normal);
        events.Should().ContainSingle();
        events[0].Entered.Should().BeFalse();
        events[0].ResultingKind.Should().Be(EngineHealthKind.Normal);
    }
}

/// <summary>
/// The smallest distribution that composes: a valid manifest declaring NO root mods. It exists so
/// engine-lifecycle tests can build a real session without dragging content in -- which is what
/// the sacrificial GameBootstrap harness used to hand them for free by hardcoding a colony.
/// </summary>
internal static class EmptyDistribution
{
    internal static readonly DistributionManifest Manifest = new(
        ManifestVersion: DistributionManifest.SupportedVersion,
        Product: new ProductInfo("tests.lifecycle", "Lifecycle Tests", "1.0.0"),
        RootMods: Array.Empty<string>(),
        Scenario: new ScenarioConfig(
            Id: "empty",
            WorldSeed: 0,
            MapWidth: 8,
            MapHeight: 8,
            ObstacleCount: 0,
            ObstacleSeed: 0,
            FactorySeed: 0,
            ItemFactorySeed: 0,
            Counts: new ScenarioCounts(0, 0, 0, 0, 0)),
        AssetRoots: Array.Empty<string>(),
        SaveNamespace: "tests.lifecycle",
        MinEngineCapabilities: Array.Empty<string>());
}
