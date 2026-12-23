using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Imaging;
using DualFrontier.DevBridge.Client.Runs;
using DualFrontier.DevBridge.Client.Tests.Fakes;
using DualFrontier.DevBridge.Client.Verdicts;
using Xunit;

namespace DualFrontier.DevBridge.Client.Tests;

/// <summary>
/// Two commands at one run. An end that one of them asked for is no failure for the other, and a run that one
/// has closed is left as it is.
/// </summary>
public sealed class SharedRunTests : IDisposable
{
    private readonly TempDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    private static string First(string output) => output.Split('\n')[0];

    // A run without processes, as a command that began before the stop has read it.
    private (TrackedRun Beside, RunStore Store) Shared(int exitCode)
    {
        File.WriteAllText(_directory.File("record"), $"exit {exitCode}\n");
        RunStore store = new(_directory.File("state"));
        store.Save(new KeptRun { RunDirectory = _directory.Path, KeeperPid = 0, KeeperStart = 0 });
        return (TrackedRun.Open(store.Load()!, store), store);
    }

    private static void Rewrite(RunStore store, KeptRun state)
    {
        store.Clear();
        store.Save(state);
    }

    [Fact]
    public async Task AnEndThatAnotherCommandAskedFor_IsNoFailure()
    {
        (TrackedRun beside, RunStore store) = Shared(exitCode: 0);
        Rewrite(store, store.Load()! with { QuitAsked = true });

        beside.Save();
        CallProblem gone = await beside.GoneAsync("before `status`");

        gone.Verdict.Should().BeNull();
        gone.Refusal.Should().Contain("already asked the engine to end");
        store.Load()!.QuitAsked.Should().BeTrue("a command that did not ask takes nothing back");
        store.Load()!.Failures.Should().BeEmpty();
    }

    [Fact]
    public async Task AKillByAnotherCommand_IsNoKillFromOutside()
    {
        (TrackedRun beside, RunStore store) = Shared(exitCode: 137);
        Rewrite(store, store.Load()! with { KilledByTool = true });

        CallProblem gone = await beside.GoneAsync("before `status`");

        gone.Verdict.Should().BeNull();
        gone.Refusal.Should().Contain("killed the engine");
        store.Load()!.Failures.Should().BeEmpty();
    }

    [Fact]
    public async Task ACrashBesideAStop_StaysACrash()
    {
        (TrackedRun beside, RunStore store) = Shared(exitCode: 134);
        Rewrite(store, store.Load()! with { QuitAsked = true, KilledByTool = true });

        (await beside.GoneAsync("before `status`")).Verdict!.Line.Should().Be("BREAKAGE: the engine crashed");
        store.Load()!.Failures.Should().ContainSingle();
    }

    [Fact]
    public void AConnectionThatEndsWhileTheEngineIsQuitting_IsNoFailure()
    {
        (TrackedRun run, RunStore store) = Shared(exitCode: 0);
        Rewrite(store, store.Load()! with { QuitAsked = true });

        CallProblem problem = run.Explain(
            BridgeResult<int>.Lost(new EngineLoss(true, null, [], "the engine closed the connection")), "status");

        problem.Verdict.Should().BeNull();
        problem.Refusal.Should().Contain("already asked the engine to end, which it is doing");
        run.State.Failures.Should().BeEmpty();
    }

    [UnixFact]
    public async Task ACommandBesideAStop_SaysThatTheEndWasAskedFor()
    {
        using CliHarness cli = new();
        TrackedRun? status = null, log = null;
        CallProblem? gone = null;
        LogReading? reading = null;
        cli.Script(engine => engine.Quit = () =>
        {
            // The stop has asked, and waits for the end like these two.
            cli.Launch.Exit(0);
            gone = status!.GoneAsync("before `status`").GetAwaiter().GetResult();
            reading = log!.ReadLogAsync(
                () => log.AttachAsync(new DevBridgeClientOptions()), 5, null, "log").GetAwaiter().GetResult();
        });
        await cli.StartAsync();
        RunStore store = new(cli.State);
        status = TrackedRun.Open(store.Load()!, store);
        log = TrackedRun.Open(store.Load()!, store);
        string verdict = Path.Combine(cli.RunDirectory, "verdict.txt");

        (int exit, string output) = await cli.RunAsync("stop");
        SpinWait.SpinUntil(() => reading is not null, TimeSpan.FromMinutes(2)).Should().BeTrue();

        exit.Should().Be(0, output);
        gone!.Verdict.Should().BeNull();
        gone.Refusal.Should().Contain("stop");
        reading!.Verdict.Line.Should().StartWith("AS INTENDED: 1 lines from the log file; ").And.Contain("stop");
        File.ReadAllText(verdict).Should().StartWith("AS INTENDED: the engine stopped when asked");
        File.Exists(cli.File("engine.json")).Should().BeFalse();
    }

    [UnixFact]
    public async Task ARunThatAnotherCommandHasClosed_IsNotWrittenAgain()
    {
        using CliHarness cli = new();
        await cli.StartAsync();
        RunStore store = new(cli.State);
        FileNotes notes = new();
        TrackedRun beside = TrackedRun.Open(store.Load()!, store, notes), late = TrackedRun.Open(store.Load()!, store);
        string directory = cli.RunDirectory;
        (await cli.RunAsync("stop")).Exit.Should().Be(0);
        byte[] picture = File.ReadAllBytes(Path.Combine(directory, "last-frame.png"));

        beside.Keep(FrameImage.FromRgb(1, 1, [9, 9, 9]));
        CallProblem broken = beside.Explain(BridgeResult<int>.Broken("nonsense"), "camera");
        CallProblem gone = await beside.GoneAsync("before `status`");
        RunClosing? closing = await late.StopAsync(null, new StopOptions { QuitTimeout = TimeSpan.FromSeconds(1) });

        broken.Verdict!.Line.Should().StartWith("BREAKAGE: ", "what was seen is said, also when nobody keeps it");
        notes.Take().Should().ContainSingle().Which.Should().Contain("another stop has closed the run");
        gone.Verdict.Should().BeNull();
        gone.Refusal.Should().Contain("closed the run").And.Contain(Path.Combine(directory, "verdict.txt"));
        closing.Should().BeNull();
        File.Exists(cli.File("engine.json")).Should().BeFalse();
        File.ReadAllBytes(Path.Combine(directory, "last-frame.png")).Should().Equal(picture);
        File.ReadAllText(Path.Combine(directory, "verdict.txt")).Should().StartWith("AS INTENDED: ");
    }

    [UnixFact]
    public async Task TwoStopsAtOnce_EndInOneVerdictAndOnePlainAnswer()
    {
        for (int round = 0; round < 4; round++)
        {
            using CliHarness cli = new();
            await cli.StartAsync();
            string verdict = Path.Combine(cli.RunDirectory, "verdict.txt");

            (int Exit, string Output)[] stops = await Task.WhenAll(
                Task.Run(() => cli.RunAsync("stop")), Task.Run(() => cli.RunAsync("stop")));

            string both = stops[0].Output + stops[1].Output;
            stops.Select(s => s.Exit).Should().BeEquivalentTo([0, 2], both);
            First(stops.Single(s => s.Exit == 0).Output).Should().Be("AS INTENDED: the engine stopped when asked");
            stops.Single(s => s.Exit == 2).Output.Should().StartWith("WRONG USE: ");
            File.ReadAllText(verdict).Should().StartWith("AS INTENDED: the engine stopped when asked");
            File.Exists(cli.File("engine.json")).Should().BeFalse();
        }
    }

    [UnixFact]
    public async Task AStopWaitsForACommandThatHoldsTheBridge_AndAForcedOneDoesNot()
    {
        using CliHarness cli = new();
        await cli.StartAsync();
        using ManualResetEventSlim asked = new();
        cli.Engine.On(DevBridgeOp.FrameCapture, (_, _) => asked.Set());
        Task<(int Exit, string Output)> shot = Task.Run(() => cli.RunAsync("shot"));
        asked.Wait(TimeSpan.FromMinutes(2)).Should().BeTrue();

        (int exit, string output) = await cli.RunAsync("stop", "--wait", "1");
        exit.Should().Be(2, output);
        First(output).Should().Be("WRONG USE: another command holds the bridge; wait for it, or `stop --force`");
        ProcessIdentity? engine = cli.Processes()[1];
        Task<(int Exit, string Output)> forced = Task.Run(() => cli.RunAsync("stop", "--force", "--wait", "1"));
        (await FakeLaunch.GoneAsync(engine)).Should().BeTrue();

        // The socket of a real engine ends with its process.
        cli.Engine.Dispose();
        (exit, output) = await forced;

        exit.Should().Be(1, output);
        First(output).Should().Be("BREAKAGE: the engine had to be killed");
        output.Should().Contain("the engine ended: killed by this tool");
        (exit, output) = await shot;
        exit.Should().Be(2, output);
        First(output).Should().StartWith("WRONG USE: ").And.Contain("stop");
    }
}
