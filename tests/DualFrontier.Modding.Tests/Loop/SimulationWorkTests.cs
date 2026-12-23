using System;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using DualFrontier.Application.Loop;
using Xunit;

namespace DualFrontier.Modding.Tests.Loop;

/// <summary>
/// Work from other threads runs on the simulation thread in the gap between two ticks
/// (CONCURRENCY_AND_MEMORY_MODEL section 1.1, context vocabulary), and each piece of it is answered
/// exactly once.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class SimulationWorkTests
{
    [Fact]
    public void WorkRunsOnTheSimulationThread_AndNeverInsideATick()
    {
        using var h = new LoopHarness();
        h.System.OnUpdate = _ => Thread.Sleep(3);
        h.Loop.Start();

        for (int i = 0; i < 20; i++)
        {
            (string? Thread, bool InTick) seen = h.Ask(() => (Thread.CurrentThread.Name, h.System.InTick));

            seen.Should().Be(("SimulationLoop", false));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WorkRunsWhilePaused_AndNoTickWithIt(bool pausedByTheEngine)
    {
        using var h = new LoopHarness();
        if (pausedByTheEngine)
        {
            h.Loop.SetPaused(true);
            h.Loop.Start();
        }
        else
        {
            h.StartPaused();
        }

        h.Ask(() => 7).Should().Be(7);
        h.Ask(() => 8).Should().Be(8);

        h.System.Runs.Should().Be(0);
    }

    [Fact]
    public void WorkPostedBeforeTheStart_RunsBeforeTheFirstTick()
    {
        using var h = new LoopHarness();
        SimulationWork<int> work = h.Loop.Post(() => h.System.Runs);

        h.Loop.Start();

        LoopHarness.Answer(work).Should().Be(0);
    }

    /// <summary>
    /// The first tick puts the loop as far behind as it can be, so the second opens a full catch-up
    /// batch. Work posted in it must not wait for the end of the batch.
    /// </summary>
    [Fact]
    public void WorkRunsBetweenTheTicksOfACatchUpBatch()
    {
        using var h = new LoopHarness();
        using var posted = new ManualResetEventSlim();
        SimulationWork<int>? work = null;
        h.System.OnUpdate = run =>
        {
            if (run == 1)
            {
                Thread.Sleep(250);
            }
            else if (run == 2)
            {
                work = h.Loop.Post(() => h.System.Runs);
                posted.Set();
            }
        };
        h.Loop.Start();

        posted.Wait(LoopHarness.Patience).Should().BeTrue();

        LoopHarness.Answer(work!).Should().Be(2);
    }

    [Fact]
    public void WorkRunsInTheOrderItWasPosted()
    {
        using var h = new LoopHarness();
        int next = 0;
        var works = new SimulationWork<int>[50];
        for (int i = 0; i < works.Length; i++)
            works[i] = h.Loop.Post(() => next++);

        h.Loop.Start();

        for (int i = 0; i < works.Length; i++)
            LoopHarness.Answer(works[i]).Should().Be(i);
    }

    /// <summary>
    /// The loop takes the lock of the queue whenever the word says that work waits. A word that went on
    /// saying so would change nothing but the cost of every gap, which no other test sees.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnceTheQueueIsEmpty_TheSignalsSaySo(bool withdrawn)
    {
        var requests = new SimulationRequests();
        var first = new SimulationWork<int>(() => 1);
        var last = new SimulationWork<int>(() => 2);
        requests.Post(first);
        requests.Post(last);
        requests.Signals.Should().Be(SimulationRequests.WorkWaiting);

        requests.TakeNext().Should().BeSameAs(first);
        requests.Signals.Should().Be(SimulationRequests.WorkWaiting, "one more waits");
        if (withdrawn)
            last.TryWithdraw().Should().BeTrue();

        requests.TakeNext().Should().BeSameAs(withdrawn ? null : last);
        requests.Signals.Should().Be(0);
    }

    /// <summary>Each piece posts the next one before it returns, so the queue is never empty.</summary>
    [Fact]
    public void ASenderThatNeverStops_DoesNotKeepTheSimulationFromTicking()
    {
        using var h = new LoopHarness();
        int Again()
        {
            Thread.Sleep(1);
            h.Loop.Post(Again);
            return 0;
        }
        h.Loop.Post(Again);

        h.Loop.Start();

        SpinWait.SpinUntil(() => h.System.Runs >= 10, LoopHarness.Patience).Should().BeTrue();
    }

    [Fact]
    public void AThrow_ReachesTheSender_AndTheLoopGoesOn()
    {
        using var h = new LoopHarness();
        h.Loop.Start();

        Action ask = () => h.Ask<int>(() => throw new FormatException("from the work"));

        ask.Should().Throw<FormatException>().WithMessage("from the work");
        int runs = h.System.Runs;
        SpinWait.SpinUntil(() => h.System.Runs > runs, LoopHarness.Patience).Should().BeTrue();
    }

    [Fact]
    public void WithdrawnWork_NeverRuns()
    {
        using var h = new LoopHarness();
        bool ran = false;
        SimulationWork<bool> work = h.Loop.Post(() => ran = true);

        work.TryWithdraw().Should().BeTrue();
        h.Loop.Start();
        h.Ask(() => 0);

        ran.Should().BeFalse();
        work.Completion.IsCanceled.Should().BeTrue();
    }

    [Fact]
    public void WorkThatHasBegun_CannotBeWithdrawn_AndAnswers()
    {
        using var h = new LoopHarness();
        using var begun = new ManualResetEventSlim();
        using var goOn = new ManualResetEventSlim();
        h.Loop.Start();
        SimulationWork<int> work = h.Loop.Post(() =>
        {
            begun.Set();
            goOn.Wait(LoopHarness.Patience);
            return 5;
        });
        begun.Wait(LoopHarness.Patience).Should().BeTrue();

        work.TryWithdraw().Should().BeFalse();
        goOn.Set();

        LoopHarness.Answer(work).Should().Be(5);
    }

    /// <summary>The simulation thread is held inside a tick, so what is asserted happens before it ends.</summary>
    [Fact]
    public void FromTheStopOn_WaitingAndNewWorkIsRefused_WhileTheLastTickStillRuns()
    {
        using var h = new LoopHarness();
        using var inTick = new ManualResetEventSlim();
        using var goOn = new ManualResetEventSlim();
        h.System.OnUpdate = _ =>
        {
            inTick.Set();
            goOn.Wait(LoopHarness.Patience);
        };
        bool ran = false;
        h.Loop.Start();
        inTick.Wait(LoopHarness.Patience).Should().BeTrue();
        SimulationWork<bool> waiting = h.Loop.Post(() => ran = true);

        bool stopped = h.Loop.TryStop(TimeSpan.Zero);
        SimulationWork<bool> late = h.Loop.Post(() => ran = true);

        stopped.Should().BeFalse("the tick is still running");
        IsRefused(waiting).Should().BeTrue();
        IsRefused(late).Should().BeTrue();
        waiting.TryWithdraw().Should().BeTrue("refused work never runs");
        goOn.Set();
        h.Loop.TryStop(LoopHarness.Patience).Should().BeTrue();
        ran.Should().BeFalse();
    }

    /// <summary>A sender that reacts to the refusal must not do so on the thread that runs the fence.</summary>
    [Fact]
    public void ASlowSender_DoesNotMakeTheFenceLonger()
    {
        using var h = new LoopHarness();
        using var goOn = new ManualResetEventSlim();
        using var reacted = new ManualResetEventSlim();
        int senderThread = 0;
        SimulationWork<int> work = h.Loop.Post(() => 0);
        _ = work.Completion.ContinueWith(
            _ =>
            {
                senderThread = Environment.CurrentManagedThreadId;
                goOn.Wait(TimeSpan.FromSeconds(5));
                reacted.Set();
            },
            TaskContinuationOptions.ExecuteSynchronously);

        int fenceThread = 0;
        bool reactedInside = true;
        var fence = new Thread(() =>
        {
            fenceThread = Environment.CurrentManagedThreadId;
            h.Loop.TryStop(LoopHarness.Patience);
            reactedInside = reacted.IsSet;
        });
        fence.Start();
        fence.Join(LoopHarness.Patience).Should().BeTrue();
        goOn.Set();
        reacted.Wait(LoopHarness.Patience).Should().BeTrue();

        reactedInside.Should().BeFalse();
        senderThread.Should().NotBe(fenceThread);
    }

    private static bool IsRefused(SimulationWork<bool> work)
        => work.Completion.IsFaulted
           && work.Completion.Exception!.InnerException is SimulationClosedException;
}
