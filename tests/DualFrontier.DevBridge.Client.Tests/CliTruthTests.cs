using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Imaging;
using DualFrontier.DevBridge.Client.Tests.Fakes;
using Xunit;

namespace DualFrontier.DevBridge.Client.Tests;

/// <summary>
/// The first line of a command never says better than what was seen, and what one command has shown is still
/// there at the stop.
/// </summary>
public sealed class CliTruthTests
{
    private const string Quarantined =
        "{{\"source\":\"mod\",\"mod\":\"{0}\",\"fault\":\"quarantined\",\"tick\":2,\"advice\":\"a\"}}";

    private static void Faulted(FakeEngine engine, params string[] mods)
        => engine.On(DevBridgeOp.Status, (r, c) => c.Reply(r, FakeEngine.Utf8(FakeEngine.StatusJson(
            3, false, "degraded", $"[{string.Join(',', mods.Select(m => string.Format(Quarantined, m)))}]"))));

    // Runs a command, checks its exit code and returns its first line.
    private static async Task<string> FirstAsync(CliHarness cli, int exit, params string[] args)
    {
        (int code, string output) = await cli.RunAsync(args);
        code.Should().Be(exit, output);
        return output.Split('\n')[0];
    }

    private static async Task EndedAsync(CliHarness cli, int code)
    {
        ProcessIdentity?[] processes = cli.Processes();
        cli.Launch.Exit(code);
        (await FakeLaunch.GoneAsync(processes)).Should().BeTrue();
    }

    [UnixFact]
    public async Task ASecondFailureOfTheAnnouncedKind_IsABreakage_ThereAndAtTheStop()
    {
        using CliHarness cli = new();
        cli.Script(engine =>
        {
            engine.On(DevBridgeOp.ComponentList, (r, c) => c.Refuse(r, DevBridgeStatus.FailProvider, "reader broke"));
            engine.On(DevBridgeOp.FrameCapture, (r, c) => c.Refuse(r, DevBridgeStatus.FailProvider, "device lost"));
        });
        await cli.StartAsync("--expect-failure", "bridge-failed:reader broke");
        string verdict = Path.Combine(cli.RunDirectory, "verdict.txt");

        (await FirstAsync(cli, 3, "components")).Should().Be("EXPECTED FAILURE: the bridge failed inside the engine");
        (await FirstAsync(cli, 1, "shot")).Should().Be("BREAKAGE: the bridge failed inside the engine");
        (int exit, string output) = await cli.RunAsync("stop");

        exit.Should().Be(1, output);
        output.Should().StartWith("BREAKAGE: the bridge failed inside the engine").And.Contain("why: device lost");
        File.ReadAllText(verdict).Should().StartWith("BREAKAGE: ").And.Contain("device lost");
    }

    [UnixFact]
    public async Task TwoOperationsThatFailWithOneMessage_AreTwoFailures()
    {
        const string Message = "NullReferenceException: Object reference not set to an instance of an object.";
        using CliHarness cli = new();
        cli.Script(engine =>
        {
            engine.On(DevBridgeOp.ComponentList, (r, c) => c.Refuse(r, DevBridgeStatus.FailProvider, Message));
            engine.On(DevBridgeOp.CameraGet, (r, c) => c.Refuse(r, DevBridgeStatus.FailProvider, Message));
        });
        await cli.StartAsync("--expect-failure", "bridge-failed:ComponentList");

        (await FirstAsync(cli, 3, "components")).Should().Be("EXPECTED FAILURE: the bridge failed inside the engine");
        (await FirstAsync(cli, 3, "components")).Should().StartWith("EXPECTED FAILURE: ");
        (await FirstAsync(cli, 1, "camera")).Should().Be("BREAKAGE: the bridge failed inside the engine");
        (int exit, string output) = await cli.RunAsync("stop");

        exit.Should().Be(1, output);
        output.Should().StartWith("BREAKAGE: the bridge failed inside the engine").And.Contain("during `camera`");
    }

    [UnixFact]
    public async Task TheSameDifferenceDrawnElsewhere_IsOneFailure()
    {
        using CliHarness cli = new();
        FrameImage.FromRgb(2, 2, new byte[12]).SavePng(cli.File("one.png"));
        await cli.StartAsync("--expect-failure", "images-differ");

        (await FirstAsync(cli, 3, "compare", "one.png", "--diff", "a.png")).Should().StartWith("EXPECTED FAILURE: ");
        (await FirstAsync(cli, 3, "compare", "one.png")).Should().StartWith("EXPECTED FAILURE: ");
        (await FirstAsync(cli, 3, "stop")).Should().Be("EXPECTED FAILURE: the picture differs from the reference");
    }

    [UnixFact]
    public async Task ASecondPictureThatDiffers_IsNotExcusedByTheFirst()
    {
        using CliHarness cli = new();
        FrameImage.FromRgb(2, 2, new byte[12]).SavePng(cli.File("one.png"));
        FrameImage.FromRgb(2, 2, new byte[12]).SavePng(cli.File("two.png"));
        await cli.StartAsync("--expect-failure", "images-differ:one.png");

        (await FirstAsync(cli, 3, "compare", "one.png")).Should().StartWith("EXPECTED FAILURE: ");
        (await FirstAsync(cli, 1, "compare", "two.png")).Should().StartWith("BREAKAGE: ");
        (int exit, string output) = await cli.RunAsync("stop");

        exit.Should().Be(1, output);
        output.Should().StartWith("BREAKAGE: the picture differs").And.Contain("two.png");
    }

    [UnixFact]
    public async Task AnAnnouncedFaultOfOneMod_DoesNotExcuseAnother()
    {
        using CliHarness cli = new();
        cli.Script(engine => Faulted(engine, "mod.x", "mod.y"));
        await cli.StartAsync("--expect-failure", "degraded:mod.x");

        (int exit, string output) = await cli.RunAsync("status");
        exit.Should().Be(1, output);
        output.Should().StartWith("BREAKAGE: the engine runs degraded").And.Contain("why: mod mod.y faulted at tick 2");
        (exit, output) = await cli.RunAsync("stop");
        exit.Should().Be(1, output);
        output.Should().StartWith("BREAKAGE: the engine runs degraded").And.Contain("why: mod mod.y faulted at tick 2");
    }

    [UnixFact]
    public async Task ATextThatOnlyTheLogHolds_DoesNotConfirmAnAnnouncement()
    {
        using CliHarness cli = new();
        cli.Script(engine => Faulted(engine, "mod.y"));
        await cli.StartAsync("--expect-failure", "degraded:Mod:a");
        while (!(await cli.RunAsync("log", "--filter", "Mod:a")).Output.Contains("[Mod:a] loaded", StringComparison.Ordinal))
        {
            await Task.Delay(20);
        }

        (await FirstAsync(cli, 1, "status")).Should().Be("BREAKAGE: the engine runs degraded");
        (await FirstAsync(cli, 1, "stop")).Should().Be("BREAKAGE: the engine runs degraded");
    }

    [UnixFact]
    public async Task ACrashIsConfirmedByTheLineThatNamesItsCause_AndByNoOther()
    {
        using CliHarness cli = new();
        await cli.StartAsync("--expect-failure", "engine-crashed:Mod:a");
        await EndedAsync(cli, 134);

        (await FirstAsync(cli, 1, "status")).Should().Be("BREAKAGE: the engine crashed");
    }

    [UnixFact]
    public async Task AStopAfterAnInterruptedOne_KnowsThatTheEndWasAskedFor()
    {
        using CliHarness cli = new();
        cli.Script(engine => engine.Quit = () =>
        {
            // What an interrupted stop leaves behind: the state as it is while the engine is ending.
            File.Copy(cli.File("engine.json"), cli.File("interrupted.json"));
            cli.Launch.Exit(0);
        });
        await cli.StartAsync();
        (await FirstAsync(cli, 0, "stop")).Should().Be("AS INTENDED: the engine stopped when asked");
        File.Move(cli.File("interrupted.json"), cli.File("engine.json"));

        (int exit, string output) = await cli.RunAsync("status");
        exit.Should().Be(2, output);
        output.Should().Contain("already asked the engine to end");
        (await FirstAsync(cli, 0, "log")).Should().StartWith("AS INTENDED: 1 lines from the log file; the engine has ended");
        (await FirstAsync(cli, 0, "stop")).Should().Be("AS INTENDED: the engine stopped when asked");
    }

    [UnixFact]
    public async Task ACrashWhileShuttingDown_IsABreakage()
    {
        using CliHarness cli = new();
        cli.Script(engine => engine.Quit = () => cli.Launch.Exit(134));
        await cli.StartAsync();

        (int exit, string output) = await cli.RunAsync("stop");

        exit.Should().Be(1, output);
        output.Should().StartWith("BREAKAGE: the engine crashed").And.Contain("where: shutting down")
            .And.Contain("the log says: [FATAL] the main loop failed: boom");
    }

    [UnixFact]
    public async Task ACrashAtTheEnd_IsNotHiddenByWhatWentWrongBefore()
    {
        using CliHarness cli = new();
        FrameImage.FromRgb(2, 2, new byte[12]).SavePng(cli.File("one.png"));
        cli.Script(engine => engine.Quit = () => cli.Launch.Exit(134));
        await cli.StartAsync("--expect-failure", "images-differ");
        (await FirstAsync(cli, 3, "compare", "one.png")).Should().StartWith("EXPECTED FAILURE: ");

        (int exit, string output) = await cli.RunAsync("stop");

        exit.Should().Be(1, output);
        output.Should().StartWith("BREAKAGE: the engine crashed").And.Contain("images-differ: the picture differs");
    }

    [UnixTheory]
    [InlineData(137, "SIGKILL")]
    [InlineData(143, "SIGTERM")]
    public async Task AnEngineKilledFromOutside_IsNotCalledCrashed_AndConfirmsNoCrash(int code, string signal)
    {
        using CliHarness cli = new();
        await cli.StartAsync("--expect-failure", "engine-crashed");
        await EndedAsync(cli, code);

        (await FirstAsync(cli, 1, "status")).Should().Be("BREAKAGE: the engine was killed from outside");
        (int exit, string output) = await cli.RunAsync("stop");
        exit.Should().Be(1, output);
        output.Should().StartWith("BREAKAGE: the engine was killed from outside").And.Contain(signal);
    }

    [UnixFact]
    public async Task AnEndThatNobodySaw_IsSaidToBeUnseen()
    {
        using CliHarness cli = new();
        await cli.StartAsync("--expect-failure", "engine-crashed");
        ProcessIdentity?[] processes = cli.Processes();
        processes[0]!.Value.Kill();
        (await FakeLaunch.GoneAsync(processes[0])).Should().BeTrue();
        cli.Launch.Exit(134);
        (await FakeLaunch.GoneAsync(processes[1])).Should().BeTrue();

        (await FirstAsync(cli, 1, "status")).Should().Be("BREAKAGE: the engine is gone, and nobody saw how it ended");
        (await FirstAsync(cli, 1, "stop")).Should().Be("BREAKAGE: the engine is gone, and nobody saw how it ended");
        (await FakeLaunch.GoneAsync(processes)).Should().BeTrue("a display ends with its run");
    }

    [UnixFact]
    public async Task AStopWithoutAKeeper_EndsTheDisplay_AndDoesNotSayThatAllWasWell()
    {
        using CliHarness cli = new();
        cli.Script(engine => engine.Quit = () => cli.Launch.Exit(134));
        await cli.StartAsync();
        ProcessIdentity?[] processes = cli.Processes();
        processes[0]!.Value.Kill();
        (await FakeLaunch.GoneAsync(processes[0])).Should().BeTrue();

        (int exit, string output) = await cli.RunAsync("stop");

        exit.Should().Be(1, output);
        output.Should().StartWith("BREAKAGE: the engine ended when it was asked to, and nobody saw how")
            .And.Contain("the log says: [FATAL] the main loop failed: boom");
        (await FakeLaunch.GoneAsync(processes)).Should().BeTrue();
    }

    [UnixTheory]
    [InlineData("engine-hung")]
    [InlineData("connection-lost")]
    [InlineData("bridge-failed")]
    public async Task AFailureThatForcesAKill_CanBeAnnouncedAndConfirmed(string code)
    {
        using CliHarness cli = new();
        await cli.StartAsync("--expect-failure", code);
        ProcessIdentity?[] processes = cli.Processes();
        switch (code)
        {
            case "engine-hung":
                cli.Engine.On(DevBridgeOp.Hello, (_, _) => { });
                break;
            case "connection-lost":
                cli.Engine.Dispose();
                break;
            default:
                cli.Engine.On(DevBridgeOp.Hello, (r, c) => c.Reply(r, new byte[3]));
                break;
        }

        (await FirstAsync(cli, 3, "status", "--wait", "1")).Should().StartWith("EXPECTED FAILURE: ");
        (int exit, string output) = await cli.RunAsync("stop", "--wait", "2");

        exit.Should().Be(3, output);
        output.Should().StartWith("EXPECTED FAILURE: ").And.Contain("the engine ended: killed by this tool");
        (await FakeLaunch.GoneAsync(processes)).Should().BeTrue();
    }

    [UnixFact]
    public async Task AKillNobodyElseIsTheReasonFor_IsABreakage_BesideAnAnnouncedFailure()
    {
        using CliHarness cli = new();
        cli.Script(engine =>
        {
            engine.On(DevBridgeOp.ComponentList, (r, c) => c.Refuse(r, DevBridgeStatus.FailProvider, "reader broke"));
            engine.Quit = () => { };
        });
        await cli.StartAsync("--expect-failure", "bridge-failed");
        (await FirstAsync(cli, 3, "components")).Should().StartWith("EXPECTED FAILURE: ");

        (await FirstAsync(cli, 1, "stop", "--quit-timeout", "1")).Should().Be("BREAKAGE: the engine had to be killed");
    }

    [UnixTheory]
    [InlineData(10u)]
    [InlineData(0u)]
    public async Task AStepThatRanFewerTicks_IsNotAsIntended_AndCountsAtTheStop(uint ran)
    {
        using CliHarness cli = new();
        cli.Script(engine => engine.On(DevBridgeOp.SimStep, (r, c) => c.Reply(r, FakeEngine.Sim(7 + ran, 3, ran))));
        await cli.StartAsync();

        (await FirstAsync(cli, 1, "step", "60")).Should().Be($"BREAKAGE: the step ran {ran} of 60 ticks");
        (await FirstAsync(cli, 1, "stop")).Should().Be($"BREAKAGE: the step ran {ran} of 60 ticks");
    }

    [UnixTheory]
    [InlineData(true, "BREAKAGE: the engine runs and does not say whether it is paused")]
    [InlineData(false, "BREAKAGE: the engine runs and is not paused as it was asked to be")]
    public async Task AStartWithoutThePauseItWasAskedFor_IsNotAsIntended_AndLeavesNothing(bool busy, string line)
    {
        using CliHarness cli = new();
        ProcessIdentity?[] processes = [];
        cli.Script(engine => engine.On(DevBridgeOp.SimState, (r, c) =>
        {
            EngineRun run = EngineRun.Open(Path.GetDirectoryName(engine.SocketPath)!, default);
            processes = [run.Engine, run.Display];
            if (busy)
            {
                c.Refuse(r, DevBridgeStatus.CondBusy, "mods are edited");
            }
            else
            {
                c.Reply(r, FakeEngine.Sim(12, 0, 0));
            }
        }));

        (await FirstAsync(cli, 1, "start", "--paused")).Should().Be(line);

        processes.Should().HaveCount(2);
        (await FakeLaunch.GoneAsync(processes)).Should().BeTrue();
        File.Exists(cli.File("engine.json")).Should().BeFalse();
    }

    [UnixFact]
    public async Task AFailedReadAtAPausedStart_IsAFailedStart()
    {
        using CliHarness cli = new();
        cli.Script(engine => engine.On(DevBridgeOp.SimState, (r, c) =>
            c.Refuse(r, DevBridgeStatus.FailProvider, "reader broke")));

        (int exit, string output) = await cli.RunAsync("start", "--paused");

        exit.Should().Be(1, output);
        output.Should().StartWith("BREAKAGE: the bridge failed inside the engine")
            .And.Contain("where: reading the state after the start");
        File.Exists(cli.File("engine.json")).Should().BeFalse();
        string run = Directory.GetDirectories(cli.File("runs")).Should().ContainSingle().Subject;
        File.ReadAllText(Path.Combine(run, "verdict.txt")).Should().StartWith("BREAKAGE: the bridge failed");
    }

    // A directory where a file is to be written stands for every reason a write can fail.
    [UnixTheory]
    [InlineData("verdict.txt")]
    [InlineData("last-frame.png.partial")]
    public async Task AFileOfTheRunThatCannotBeWritten_IsSaidBelowTheVerdict(string file)
    {
        using CliHarness broken = new();
        broken.Script(engine => engine.Quit = () => broken.Launch.Exit(134));
        using CliHarness clean = new();
        await broken.StartAsync();
        await clean.StartAsync();
        Directory.CreateDirectory(Path.Combine(broken.RunDirectory, file));
        Directory.CreateDirectory(Path.Combine(clean.RunDirectory, file));

        (int exit, string output) = await broken.RunAsync("stop");
        exit.Should().Be(1, output);
        output.Should().StartWith("BREAKAGE: the engine crashed").And.Contain("NOT WRITTEN: ").And.Contain(file.Split('.')[0]);
        (exit, output) = await clean.RunAsync("stop");
        exit.Should().Be(0, output);
        output.Should().StartWith("AS INTENDED: the engine stopped when asked").And.Contain("NOT WRITTEN: ");
        File.Exists(clean.File("engine.json")).Should().BeFalse();
    }

    [UnixFact]
    public async Task ABreakageThatCannotBeKept_IsStillOne()
    {
        using CliHarness cli = new();
        await cli.StartAsync();
        await EndedAsync(cli, 139);
        Directory.CreateDirectory(cli.File("engine.json.partial"));

        (int exit, string output) = await cli.RunAsync("status");

        exit.Should().Be(1, output);
        output.Should().StartWith("BREAKAGE: the engine crashed").And.Contain("NOT WRITTEN: ").And.Contain("was not saved");
    }

    [UnixFact]
    public async Task ADifferenceThatCannotBeDrawn_IsStillADifference()
    {
        using CliHarness cli = new();
        Directory.CreateDirectory(cli.File("d.png"));
        FrameImage.FromRgb(1, 1, [1, 2, 3]).SavePng(cli.File("a.png"));
        FrameImage.FromRgb(1, 1, [1, 2, 9]).SavePng(cli.File("b.png"));

        (int exit, string output) = await cli.RunAsync("compare", "a.png", "b.png", "--diff", "d.png");

        exit.Should().Be(1, output);
        output.Should().StartWith("BREAKAGE: the picture differs").And.Contain("NOT WRITTEN: ").And.Contain("d.png");
    }

    [UnixFact]
    public async Task ARunThatCannotBeKept_IsNotLeftRunning()
    {
        using CliHarness cli = new();
        Directory.CreateDirectory(cli.File("engine.json.partial"));
        ProcessIdentity?[] processes = [];
        cli.Script(engine => engine.On(DevBridgeOp.SimState, (r, c) =>
        {
            EngineRun run = EngineRun.Open(Path.GetDirectoryName(engine.SocketPath)!, default);
            processes = [run.Engine, run.Display];
            c.Reply(r, FakeEngine.Sim(0, 1, 0));
        }));

        (await FirstAsync(cli, 2, "start", "--paused")).Should().StartWith("WRONG USE: ");

        processes.Should().HaveCount(2);
        (await FakeLaunch.GoneAsync(processes)).Should().BeTrue();
    }

    [UnixFact]
    public async Task ARunDirectoryThatIsGone_LocksNobodyOut_AndStopEndsWhatLives()
    {
        using CliHarness cli = new();
        await cli.StartAsync();
        ProcessIdentity?[] processes = cli.Processes();
        Directory.Delete(cli.RunDirectory, recursive: true);

        (await cli.RunAsync("start")).Output.Should().Contain("an engine is already running");
        (int exit, string output) = await cli.RunAsync("status");
        exit.Should().Be(1, output);
        output.Should().StartWith("BREAKAGE: the connection to the engine ended and the engine still runs")
            .And.Contain("is gone, and the socket with it");
        (exit, output) = await cli.RunAsync("stop");
        exit.Should().Be(1, output);
        output.Should().StartWith("BREAKAGE: the connection to the engine ended").And.Contain("killed by this tool");
        (await FakeLaunch.GoneAsync(processes)).Should().BeTrue();

        await cli.StartAsync();
        (await FirstAsync(cli, 0, "stop")).Should().StartWith("AS INTENDED");
    }

    [UnixFact]
    public async Task TheLogOfAnEngineThatHangs_ShowsTheHang_AndTheStopKnowsIt()
    {
        using CliHarness cli = new();
        await cli.StartAsync();
        cli.Engine.On(DevBridgeOp.Hello, (_, _) => { });

        (int exit, string output) = await cli.RunAsync("log", "--wait", "1");
        exit.Should().Be(1, output);
        output.Should().StartWith("BREAKAGE: the engine stopped answering").And.Contain("\n[Mod:a] loaded\n");

        cli.Engine.On(DevBridgeOp.Hello, cli.Engine.Healthy);
        (await FirstAsync(cli, 1, "stop")).Should().Be("BREAKAGE: the engine stopped answering");
    }

    [UnixFact]
    public async Task AHangOfTheWholeEngine_IsOneFailure_AlsoWhenAStepMetItFirst()
    {
        using CliHarness cli = new();
        await cli.StartAsync("--expect-failure", "engine-hung");
        cli.Engine.On(DevBridgeOp.SimStep, (_, _) => cli.Engine.On(DevBridgeOp.Hello, (_, _) => { }));

        foreach (string command in (string[])["step", "shot", "log", "stop"])
        {
            (await FirstAsync(cli, 3, command, "--wait", "1")).Should().Be("EXPECTED FAILURE: the engine stopped answering");
        }
    }

    [UnixFact]
    public async Task WhatKeptTheStopFromAsking_IsWhatItSays()
    {
        using CliHarness cli = new();
        await cli.StartAsync();
        cli.Engine.On(DevBridgeOp.Hello, (_, _) => { });

        (int exit, string output) = await cli.RunAsync("stop", "--wait", "1");

        exit.Should().Be(1, output);
        output.Should().StartWith("BREAKAGE: the engine stopped answering").And.Contain("where: attaching for the stop")
            .And.Contain("killed by this tool");
    }

    [UnixFact]
    public async Task TheHelp_NamesTheBuildsTheCommandTakes_AndNoOther()
    {
        using CliHarness cli = new();

        string help = (await cli.RunAsync("--help")).Output;

        help.Should().Contain("[--build debug|release]")
            .And.Contain("The mods of the scene can be restarted in a Debug build only.");
        // Nothing is built in this directory, so each word the help names gets as far as the search.
        foreach (string build in (string[])["debug", "release"])
        {
            (await FirstAsync(cli, 2, "start", "--build", build)).Should()
                .StartWith("WRONG USE: there is no ").And.Contain(" build of the Launcher");
        }

        (await FirstAsync(cli, 2, "start", "--build", "profile")).Should()
            .Be("WRONG USE: a build is Debug or Release, not \"profile\"");
    }

    [UnixFact]
    public async Task AMissingDisplayServer_IsNamed()
    {
        using CliHarness cli = new() { Alter = options => options with { DisplayCommand = ["no-such-Xvfb"] } };

        (await FirstAsync(cli, 1, "start")).Should().Be(
            "BREAKAGE: the virtual display did not start: no-such-Xvfb is not installed or not on the PATH");
    }
}
