using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using AwesomeAssertions;
using DualFrontier.Application.Loop;
using DualFrontier.Core.Interop.DevBridge;
using Xunit;

namespace DualFrontier.Modding.Tests.Loop;

/// <summary>
/// The pause with its owners, and the step (TIME_AND_CONSISTENCY_MODEL section 4.1, pause). A
/// loop can only be slower than its clock, so the tests of a burst bound the ticks from above and
/// hold on a loaded machine.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class SimulationPauseAndStepTests
{
    private const double StepMs = 1000.0 / GameLoop.TargetTps;

    [Fact]
    public void TheOwnersHaveTheNumbersOfTheBridgeContract()
    {
        ((uint)PauseOwners.Bridge).Should().Be(DevBridgeContract.PausedByBridge);
        ((uint)PauseOwners.Engine).Should().Be(DevBridgeContract.PausedByEngine);
        ((uint)PauseOwners.Screen).Should().Be(DevBridgeContract.PausedByScreen);
    }

    [Fact]
    public void NeitherOwnerReleasesTheHoldOfTheOther()
    {
        using var h = new LoopHarness();
        h.StartPaused();
        h.Loop.SetPaused(true);

        h.Ask(h.Loop.ResumeForBridge).PauseOwners.Should().Be(PauseOwners.Engine);
        h.Ask(h.Loop.PauseForBridge).PauseOwners.Should().Be(PauseOwners.Bridge | PauseOwners.Engine);
        h.Loop.SetPaused(false);

        h.Ask(h.Loop.ReadState).Should().Be(new SimulationState(0, PauseOwners.Bridge));
        h.Loop.IsPaused.Should().BeTrue();
        h.System.Runs.Should().Be(0);
    }

    [Fact]
    public void TheSimulationRunsAgain_OnceTheLastOwnerReleases()
    {
        using var h = new LoopHarness();
        h.StartPaused();

        h.Ask(h.Loop.ResumeForBridge).PauseOwners.Should().Be(PauseOwners.None);

        SpinWait.SpinUntil(() => h.System.Runs > 0, LoopHarness.Patience).Should().BeTrue();
    }

    /// <summary>
    /// The window, the menu and the bridge take and release the pause in any order; the simulation runs only once
    /// the last of them has let go.
    /// </summary>
    [Theory]
    [InlineData("focus", "engine", "bridge")]
    [InlineData("focus", "bridge", "engine")]
    [InlineData("engine", "focus", "bridge")]
    [InlineData("engine", "bridge", "focus")]
    [InlineData("bridge", "focus", "engine")]
    [InlineData("bridge", "engine", "focus")]
    public void TheHoldOfTheFocus_StandsBesideTheOthers_InEveryOrder(string first, string second, string third)
    {
        using var h = new LoopHarness();
        foreach (string owner in new[] { "engine", "focus" })
            Hold(h, owner, held: true);
        h.StartPaused();
        h.Loop.PauseOwners.Should().Be(PauseOwners.Bridge | PauseOwners.Engine | PauseOwners.Focus);

        Hold(h, first, held: false);
        Hold(h, second, held: false);
        Thread.Sleep(100);
        h.Loop.IsPaused.Should().BeTrue();
        h.System.Runs.Should().Be(0);

        // Taken again after the others, it still holds alone.
        Hold(h, first, held: true);
        Hold(h, third, held: false);
        h.Loop.IsPaused.Should().BeTrue();
        Hold(h, first, held: false);
        h.Loop.PauseOwners.Should().Be(PauseOwners.None);
        SpinWait.SpinUntil(() => h.System.Runs > 0, LoopHarness.Patience).Should().BeTrue();
    }

    /// <summary>A window tells of the same focus more than once, and no count is kept of it.</summary>
    [Fact]
    public void TheHoldOfTheFocus_IsOneHowOftenItIsTaken()
    {
        using var h = new LoopHarness();
        h.Loop.SetPausedByFocus(false);
        h.Loop.SetPausedByFocus(true);
        h.Loop.SetPausedByFocus(true);
        h.Loop.PauseOwners.Should().Be(PauseOwners.Focus);

        h.Loop.SetPausedByFocus(false);

        h.Loop.PauseOwners.Should().Be(PauseOwners.None);
    }

    /// <summary>Work that waits and the pause share one word, and neither may be taken for the other.</summary>
    [Fact]
    public void WorkIsDone_WhileOnlyTheFocusHoldsThePause()
    {
        using var h = new LoopHarness();
        h.Loop.SetPausedByFocus(true);
        h.Loop.Start();

        h.Ask(h.Loop.ReadState).Should().Be(new SimulationState(0, PauseOwners.Focus));
        h.Ask(h.Loop.ReadState).PauseOwners.Should().Be(PauseOwners.Focus);
        h.Ask(h.Loop.PauseForBridge);
        h.Ask(() => h.Loop.Step(2)).TicksRun.Should().Be(2, "the window needs nothing to stand still");
        h.Ask(h.Loop.ResumeForBridge).PauseOwners.Should().Be(PauseOwners.Focus);
        h.System.Runs.Should().Be(2);
    }

    /// <summary>
    /// The bit of the work that waits must be none of the owners: the last work that is taken clears it, and a pause
    /// menu would let the scene run on.
    /// </summary>
    [Fact]
    public void HeldByAScreen_WorkIsPostedAndRun_AndItIsStillPaused()
    {
        using var h = new LoopHarness();
        h.Loop.SetPausedByScreen(true);
        h.Loop.Start();

        h.Ask(h.Loop.ReadState).Should().Be(new SimulationState(0, PauseOwners.Screen));
        h.Ask(h.Loop.ReadState).PauseOwners.Should().Be(PauseOwners.Screen);
        Thread.Sleep(100);
        h.System.Runs.Should().Be(0);
        h.Ask(h.Loop.PauseForBridge);
        h.Ask(() => h.Loop.Step(2)).TicksRun.Should().Be(2, "a screen hinders nobody");
        h.Ask(h.Loop.ResumeForBridge).PauseOwners.Should().Be(PauseOwners.Screen);
        h.System.Runs.Should().Be(2);

        h.Loop.SetPausedByScreen(false);
        SpinWait.SpinUntil(() => h.System.Runs > 2, LoopHarness.Patience).Should().BeTrue();
    }

    /// <summary>The menu of the mods opens from the pause menu, takes the hold of the engine and gives it back.</summary>
    [Fact]
    public void TheModMenuClosedUnderAScreenHold_LeavesThePause()
    {
        using var h = new LoopHarness();
        h.Loop.SetPausedByScreen(true);
        h.Loop.Start();
        var menu = new LoopHold(h.Loop);

        menu.Take();
        SpinWait.SpinUntil(() => menu.IsStill, LoopHarness.Patience).Should().BeTrue();
        h.Loop.PauseOwners.Should().Be(PauseOwners.Engine | PauseOwners.Screen);
        menu.Release();

        h.Ask(h.Loop.ReadState).PauseOwners.Should().Be(PauseOwners.Screen);
        Thread.Sleep(100);
        h.System.Runs.Should().Be(0);
    }

    [Fact]
    public void AfterTheAnswerOfAPause_NoTickRunsAndNoneStarts()
    {
        using var h = new LoopHarness();
        h.System.OnUpdate = _ => Thread.Sleep(20);
        h.Loop.Start();
        SpinWait.SpinUntil(() => h.System.Runs > 2, LoopHarness.Patience).Should().BeTrue();

        SimulationState state = h.Ask(h.Loop.PauseForBridge);
        bool inTick = h.System.InTick;
        Thread.Sleep(200);

        inTick.Should().BeFalse();
        h.System.Runs.Should().Be((int)state.Tick);
        h.Loop.Tick.Should().Be(state.Tick);
    }

    /// <summary>
    /// The first tick opens a full catch-up batch, and the pause comes in its first tick. The rest of
    /// the batch must neither run now nor come back after the pause.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APauseInsideACatchUpBatch_EndsTheBatch_AndOwesNothing(bool byTheEngine)
    {
        using var h = new LoopHarness();
        using var asked = new ManualResetEventSlim();
        var stamps = new List<long>();
        h.System.OnUpdate = run =>
        {
            if (run == 1)
            {
                Thread.Sleep(250);
            }
            else if (run == 2)
            {
                if (byTheEngine)
                    h.Loop.SetPaused(true);
                else
                    h.Loop.Post(h.Loop.PauseForBridge);
                asked.Set();
            }
            else
            {
                stamps.Add(Stopwatch.GetTimestamp());
            }
        };
        h.Loop.Start();
        asked.Wait(LoopHarness.Patience).Should().BeTrue();
        Thread.Sleep(200);

        h.System.Runs.Should().Be(2);

        // The engine is released from inside a gap, so that the moment is known exactly.
        long released = h.Ask(() =>
        {
            long now = Stopwatch.GetTimestamp();
            if (byTheEngine)
                h.Loop.SetPaused(false);
            else
                h.Loop.ResumeForBridge();
            return now;
        });

        AssertNoBurst(h, stamps, released, firstRun: 3, slackMs: byTheEngine ? 40 : 1);
    }

    [Fact]
    public void AResumeRightAfterALongStep_DoesNotBurst()
    {
        using var h = new LoopHarness();
        var stamps = new List<long>();
        h.System.OnUpdate = run =>
        {
            if (run <= 10)
                Thread.Sleep(30);
            else
                stamps.Add(Stopwatch.GetTimestamp());
        };
        h.StartPaused();

        long released = h.Ask(() =>
        {
            h.Loop.Step(10).TicksRun.Should().Be(10);
            long now = Stopwatch.GetTimestamp();
            h.Loop.ResumeForBridge();
            return now;
        });

        AssertNoBurst(h, stamps, released, firstRun: 11, slackMs: 1);
    }

    /// <summary>
    /// A resume that releases nothing must not take time from a simulation that runs. Here one is asked
    /// for in every gap, so a loop that forgot the clock each time would never owe a tick.
    /// </summary>
    [Fact]
    public void AResumeWithoutAHold_TakesNoTimeFromTheSimulation()
    {
        using var h = new LoopHarness();
        SimulationState Again()
        {
            Thread.Sleep(1);
            h.Loop.Post(Again);
            return h.Loop.ResumeForBridge();
        }
        h.Loop.Post(Again);

        h.Loop.Start();

        SpinWait.SpinUntil(() => h.System.Runs >= 5, LoopHarness.Patience).Should().BeTrue();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    public void AStepRunsExactlyThatManyTicks_AndStandsStillAgain(int count)
    {
        using var h = new LoopHarness();
        h.StartPaused();

        StepResult first = h.Ask(() => h.Loop.Step(count));
        StepResult second = h.Ask(() => h.Loop.Step(count));
        Thread.Sleep(100);

        first.Should().Be(new StepResult(StepStatus.Stepped, count, new SimulationState(count, PauseOwners.Bridge)));
        second.Should().Be(new StepResult(StepStatus.Stepped, count, new SimulationState(2 * count, PauseOwners.Bridge)));
        h.System.Runs.Should().Be(2 * count);
    }

    /// <summary>
    /// A picture that is asked for after the answer of a step must show that step, so the frame that
    /// drains the bridge has to find the last tick there (CONCURRENCY_AND_MEMORY_MODEL section 4,
    /// edge 6). The bridge is drained inside the work item, where the answer is still to come: from
    /// outside, a command that is queued right after the answer could be there in time by luck.
    /// </summary>
    [Fact]
    public void WhenAStepAnswersWithATick_ThePresentationBridgeAlreadyHoldsIt()
    {
        using var h = new LoopHarness();
        h.StartPaused();

        (StepResult step, List<int> told) = h.Ask(() => (h.Loop.Step(3), h.DrainTicks()));

        step.State.Tick.Should().Be(3);
        told.Should().Equal(1, 2, 3);
    }

    [Fact]
    public void AStepIsRefused_UnlessTheBridgeAloneHoldsThePause()
    {
        using var h = new LoopHarness();
        h.Loop.SetPaused(true);
        h.Loop.Start();

        h.Ask(() => h.Loop.Step(1)).Status.Should().Be(StepStatus.NotPaused);
        h.Ask(h.Loop.PauseForBridge);
        h.Ask(() => h.Loop.Step(1)).Status.Should().Be(StepStatus.HeldByEngine);
        h.System.Runs.Should().Be(0);

        h.Loop.SetPaused(false);
        h.Ask(() => h.Loop.Step(1)).TicksRun.Should().Be(1);
    }

    [Fact]
    public void AStepIsRefused_WhileTheSimulationRuns()
    {
        using var h = new LoopHarness();
        h.Loop.Start();

        StepResult step = h.Ask(() => h.Loop.Step(1));

        step.Status.Should().Be(StepStatus.NotPaused);
        step.TicksRun.Should().Be(0);
    }

    [Fact]
    public void AStepEndsAfterTheTickInProgress_WhenTheLoopIsCancelled()
    {
        using var h = new LoopHarness();
        h.StartPaused();
        h.System.OnUpdate = run =>
        {
            if (run == 3)
                h.Loop.TryStop(TimeSpan.Zero);
        };

        StepResult step = h.Ask(() => h.Loop.Step(1000));

        step.Status.Should().Be(StepStatus.Stepped);
        step.TicksRun.Should().Be(3);
        step.State.Tick.Should().Be(3);
    }

    /// <summary>The mod menu changes the graph while it holds the pause, so a step may not run on under it.</summary>
    [Fact]
    public void AStepEndsAfterTheTickInProgress_WhenTheEngineTakesThePause()
    {
        using var h = new LoopHarness();
        h.StartPaused();
        h.System.OnUpdate = run =>
        {
            if (run == 3)
                h.Loop.SetPaused(true);
        };

        StepResult step = h.Ask(() => h.Loop.Step(1000));

        step.TicksRun.Should().Be(3);
        step.State.PauseOwners.Should().Be(PauseOwners.Bridge | PauseOwners.Engine);
    }

    [Fact]
    public void OutsideOfPostedWork_TheTurnMembersThrow()
    {
        using var h = new LoopHarness();
        h.StartPaused();

        foreach (Action call in new Action[]
                 {
                     () => h.Loop.Step(1), () => h.Loop.ReadState(),
                     () => h.Loop.PauseForBridge(), () => h.Loop.ResumeForBridge(),
                     () => _ = h.Loop.TickThrew,
                 })
        {
            call.Should().Throw<InvalidOperationException>();
        }
        h.System.Runs.Should().Be(0);
    }

    /// <summary>
    /// The state after a tick that threw is undefined, so the throw must leave the loop even though
    /// the work item handed it to its sender (CONCURRENCY_AND_MEMORY_MODEL section 7, fault policy).
    /// The gap is run on this thread, because the throw would end the test process on its own.
    /// </summary>
    [Fact]
    public void ATickThatThrowsInsideAStep_ReachesTheSender_AndEndsTheLoop()
    {
        using var h = new LoopHarness();
        h.System.OnUpdate = _ => throw new InvalidOperationException("core fault");
        bool before = true;
        bool after = false;
        SimulationWork<StepResult> work = h.Loop.Post(() =>
        {
            h.Loop.PauseForBridge();
            before = h.Loop.TickThrew;
            try
            {
                return h.Loop.Step(1);
            }
            finally
            {
                after = h.Loop.TickThrew;
            }
        });
        MethodInfo gap = typeof(GameLoop).GetMethod("MustStandStill", BindingFlags.Instance | BindingFlags.NonPublic)!;

        Action run = () => gap.Invoke(h.Loop, BindingFlags.DoNotWrapExceptions, null, null, null);

        run.Should().Throw<AggregateException>().WithInnerException<InvalidOperationException>().WithMessage("core fault");
        work.Completion.IsFaulted.Should().BeTrue();
        before.Should().BeFalse();
        after.Should().BeTrue("the sender must know that the process ends");
    }

    private static void Hold(LoopHarness h, string owner, bool held)
    {
        if (owner == "focus")
            h.Loop.SetPausedByFocus(held);
        else if (owner == "engine")
            h.Loop.SetPaused(held);
        else
            h.Ask(() => held ? h.Loop.PauseForBridge() : h.Loop.ResumeForBridge());
    }

    /// <summary>
    /// The time of the simulation starts at the release with less than one step on the clock, so its
    /// n-th tick cannot come earlier than n-1 steps after it.
    /// </summary>
    private static void AssertNoBurst(LoopHarness h, List<long> stamps, long released, int firstRun, double slackMs)
    {
        const int Ticks = 4;
        SpinWait.SpinUntil(() => h.System.Runs >= firstRun + Ticks, LoopHarness.Patience).Should().BeTrue();
        h.Loop.TryStop(LoopHarness.Patience).Should().BeTrue();

        for (int n = 1; n <= Ticks; n++)
        {
            Stopwatch.GetElapsedTime(released, stamps[n - 1]).TotalMilliseconds
                .Should().BeGreaterThanOrEqualTo((n - 1) * StepMs - slackMs, $"tick {n} after the pause must not be hurried");
        }
    }
}
