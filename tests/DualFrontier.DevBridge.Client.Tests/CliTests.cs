using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using AwesomeAssertions;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Imaging;
using DualFrontier.DevBridge.Client.Tests.Fakes;
using Xunit;

namespace DualFrontier.DevBridge.Client.Tests;

/// <summary>The commands and their verdicts, against scripts and a fake engine.</summary>
public sealed class CliTests
{
    private static string First(string output) => output.Split('\n')[0];

    [UnixFact]
    public async Task AWholeRun_KeepsTheEngineBetweenCalls_AndEndsAsIntended()
    {
        using CliHarness cli = new();

        (int exit, string output) = await cli.RunAsync("start", "--paused");
        exit.Should().Be(0, output);
        First(output).Should().Be("AS INTENDED: the engine runs on a virtual display, paused at tick 7");
        output.Should().Contain("display: :7, the software driver").And.Contain("contract 1.2");
        ProcessIdentity?[] processes = cli.Processes();
        FakeLaunch.Alive(processes).Should().HaveCount(3);

        (exit, output) = await cli.RunAsync("status");
        exit.Should().Be(0, output);
        output.Should().Contain("scene 1 runs: tick 7, paused, health normal\n").And.Contain("mod.core 1.0.0 active").And.Contain("phase 0  Needs");

        (exit, output) = await cli.RunAsync("shot", "--out", "before.png");
        exit.Should().Be(0, output);
        FrameImage.LoadPng(cli.File("before.png")).Width.Should().Be(2);

        (exit, output) = await cli.RunAsync("step", "30");
        exit.Should().Be(0, output);
        First(output).Should().Be("AS INTENDED: stepped: ran 30 ticks, tick 37, paused by the bridge");

        (await cli.RunAsync("resume")).Output.Should().Contain("released the pause: tick 37, running");
        (await cli.RunAsync("pause")).Output.Should().Contain("paused by the bridge");
        (await cli.RunAsync("camera")).Output.Should().StartWith("AS INTENDED: the camera was read")
            .And.Contain("zoom 2, window 1280x720");
        (await cli.RunAsync("camera", "--x", "-3.5")).Output.Should().StartWith("AS INTENDED: the camera was moved")
            .And.Contain("x -3.5, y 20, zoom 2");
        (await cli.RunAsync("key", "F10")).Output.Should().StartWith("AS INTENDED: the key F10 was sent")
            .And.Contain("2 events, 0 taken; nothing that takes input is open");
        (await cli.RunAsync("key", "Tab", "--with", "shift", "--action", "press", "--count", "3")).Exit.Should().Be(0);
        (await cli.RunAsync("move", "1100", "640")).Output.Should().StartWith("AS INTENDED: the mouse was moved")
            .And.Contain("3 events, 3 taken");
        (await cli.RunAsync("click", "1100", "640", "--button", "right")).Output.Should().StartWith("AS INTENDED: the mouse was clicked");
        (await cli.RunAsync("wheel", "1100", "640", "-3")).Output.Should().StartWith("AS INTENDED: the wheel was turned");
        (await cli.RunAsync("components")).Output.Should().Contain("Game.PositionComponent");
        (await cli.RunAsync("entities", "Position", "--limit", "2")).Output.Should()
            .Contain("12 entities hold Position").And.Contain("5:3");
        (await cli.RunAsync("read", "Position", "3:2")).Output.Should().Contain("\"X\": 4");
        (await cli.RunAsync("log", "--filter", "Mod")).Output.Should().Contain("[Mod:b] loaded");

        int asked = cli.Engine.Requests.Count;
        foreach ((string[] args, string says) in new (string[], string)[]
                 {
                     (["step", "1001"], "step is a whole number from 1 to 1000, not \"1001\""),
                     (["entities", "Position", "--limit", "0"], "--limit is a whole number from 1 to 1000"),
                     (["entities", "Position", "--limit", "1001"], "--limit is a whole number from 1 to 1000"),
                     (["log", "--lines", "1001"], "--lines is a whole number from 1 to 1000"),
                     (["camera", "--zoom", "0"], "--zoom is a number above 0"),
                     (["key", "F10", "--count", "101"], "--count is a whole number from 1 to 100"),
                     (["key", "F10", "--action", "hit"], "the action of a key is tap, press or release"),
                     (["key", "F10", "--with", "shift+x"], "modifiers are control, shift and alt"),
                     (["move", "-1", "2"], "X is a whole number of 0 or more"),
                     (["click", "1", "2", "--button", "side"], "a button is left, right or middle"),
                     (["wheel", "1", "2", "0"], "the wheel turns by at least one notch"),
                     (["wheel", "1", "2", "101"], "the number of notches is a whole number from -100 to 100"),
                 })
        {
            (exit, output) = await cli.RunAsync(args);
            exit.Should().Be(2, output);
            output.Should().StartWith("WRONG USE: " + says);
        }
        cli.Engine.Requests.Should().HaveCount(asked, "a limit is known without the engine");

        (exit, output) = await cli.RunAsync("compare", "before.png");
        exit.Should().Be(0, output);
        First(output).Should().StartWith("AS INTENDED: the pictures match");

        (exit, output) = await cli.RunAsync("stop");
        exit.Should().Be(0, output);
        First(output).Should().Be("AS INTENDED: the engine stopped when asked");
        output.Should().Contain("where: the whole run, 37 ticks").And.Contain("last frame: ")
            .And.Contain("| [Mod:a] loaded");
        File.Exists(cli.File("engine.json")).Should().BeFalse();
        (await FakeLaunch.GoneAsync(processes)).Should().BeTrue();
    }

    [UnixFact]
    public async Task TheVerdictComesFirstInJsonToo()
    {
        using CliHarness cli = new();
        await cli.StartAsync();

        JsonElement answer = await cli.JsonAsync(0, "step", "2");
        JsonElement stop = await cli.JsonAsync(0, "stop");

        answer.EnumerateObject().First().Name.Should().Be("verdict");
        answer.GetProperty("verdict").GetProperty("kind").GetString().Should().Be("as-intended");
        answer.GetProperty("result").GetProperty("tick").GetInt64().Should().Be(9);
        stop.GetProperty("verdict").GetProperty("lastFrame").GetString().Should().EndWith("last-frame.png");
        stop.GetProperty("result").GetProperty("exitCode").GetInt32().Should().Be(0);
    }

    [UnixFact]
    public async Task AnEngineThatDiesBetweenCalls_IsABreakageWithItsCause_AndTheLogStillReads()
    {
        using CliHarness cli = new();
        await cli.StartAsync();
        ProcessIdentity?[] processes = cli.Processes();
        cli.Launch.Exit(134);
        (await FakeLaunch.GoneAsync(processes)).Should().BeTrue("the keeper takes the display down with the engine");

        (int exit, string output) = await cli.RunAsync("status");
        exit.Should().Be(1, output);
        First(output).Should().Be("BREAKAGE: the engine crashed");
        output.Should().Contain("where: before `status`").And.Contain("exit code 134").And.Contain("boom");

        (exit, output) = await cli.RunAsync("log", "--lines", "3");
        exit.Should().Be(1, output);
        output.Should().Contain("[FATAL] the main loop failed: boom");

        (exit, output) = await cli.RunAsync("stop");
        exit.Should().Be(1, output);
        First(output).Should().Be("BREAKAGE: the engine crashed");
        output.Should().Contain("| [FATAL] the main loop failed: boom");
        File.Exists(cli.File("engine.json")).Should().BeFalse();
    }

    [UnixFact]
    public async Task AnAnnouncedCrashThatComes_IsConfirmed_DuringTheCallAndAtTheStop()
    {
        using CliHarness cli = new();
        cli.Script(engine => engine.On(DevBridgeOp.SimStep, (r, c) =>
        {
            cli.Launch.Exit(134);
            c.Close();
        }));
        await cli.StartAsync("--expect-failure", "engine-crashed:boom");

        (int exit, string output) = await cli.RunAsync("step", "3");
        exit.Should().Be(3, output);
        First(output).Should().Be("EXPECTED FAILURE: the engine crashed");
        output.Should().Contain("during `step 3`");

        (exit, output) = await cli.RunAsync("stop");
        exit.Should().Be(3, output);
        First(output).Should().Be("EXPECTED FAILURE: the engine crashed");
    }

    [UnixFact]
    public async Task AnAnnouncedFailureThatDoesNotCome_IsABreakageAtTheStop()
    {
        using CliHarness cli = new();
        await cli.StartAsync("--expect-failure", "engine-crashed");

        (await cli.RunAsync("status")).Exit.Should().Be(0, "it is not due yet");
        (int exit, string output) = await cli.RunAsync("stop");

        exit.Should().Be(1, output);
        First(output).Should().Be("BREAKAGE: the announced failure did not happen: engine-crashed");
    }

    [UnixFact]
    public async Task APictureThatDiffers_StaysInTheVerdictOfTheRun()
    {
        using CliHarness cli = new();
        await cli.StartAsync();
        FrameImage.FromRgb(2, 2, new byte[12]).SavePng(cli.File("black.png"));

        (int exit, string output) = await cli.RunAsync("compare", "black.png", "--diff", "d.png");
        exit.Should().Be(1, output);
        First(output).Should().Be("BREAKAGE: the picture differs from the reference");
        output.Should().Contain("4 pixels differ");
        File.Exists(cli.File("d.png")).Should().BeTrue();

        (exit, output) = await cli.RunAsync("compare", "black.png", "--expect-difference");
        exit.Should().Be(0, output);
        First(output).Should().StartWith("AS INTENDED: the pictures differ, as announced: 4 pixels differ");

        (exit, output) = await cli.RunAsync("stop");
        exit.Should().Be(1, output);
        First(output).Should().Be("BREAKAGE: the picture differs from the reference");
    }

    [UnixFact]
    public async Task AnAnnouncedChange_IsAsIntendedWhenItComes_AndStaysABreakageWhenItDoesNot()
    {
        using CliHarness cli = new();
        await cli.StartAsync();
        FrameImage.FromRgb(2, 2, new byte[12]).SavePng(cli.File("black.png"));
        (await cli.RunAsync("shot", "--out", "now.png")).Exit.Should().Be(0);

        (await cli.RunAsync("compare", "black.png", "--expect-difference")).Exit.Should().Be(0);
        (await cli.RunAsync("status")).Exit.Should().Be(0);
        (await cli.RunAsync("compare", "now.png", "--expect-difference")).Exit.Should().Be(1);
        (int exit, string output) = await cli.RunAsync("stop");

        exit.Should().Be(1, output);
        First(output).Should().Be("BREAKAGE: the picture stayed the same although a change was announced");
    }

    [Fact]
    public async Task TwoFiles_AreComparedWithoutAnEngine()
    {
        using CliHarness cli = new();
        FrameImage.FromRgb(1, 1, [1, 2, 3]).SavePng(cli.File("a.png"));
        FrameImage.FromRgb(1, 1, [1, 2, 9]).SavePng(cli.File("b.png"));

        (await cli.RunAsync("compare", "a.png", "a.png")).Exit.Should().Be(0);
        (await cli.RunAsync("compare", "a.png", "b.png")).Exit.Should().Be(1);
        (await cli.RunAsync("compare", "a.png", "b.png", "--tolerance", "6")).Exit.Should().Be(0);
        (await cli.RunAsync("compare", "a.png", "b.png", "--max-different=1")).Exit.Should().Be(0);
        (int exit, string output) = await cli.RunAsync("compare", "a.png", "b.png", "--expect-difference");
        exit.Should().Be(0, output);
        First(output).Should().StartWith("AS INTENDED: the pictures differ, as announced: 1 pixels differ");
        (exit, output) = await cli.RunAsync("compare", "a.png", "a.png", "--expect-difference");
        exit.Should().Be(1, output);
        First(output).Should().Be("BREAKAGE: the picture stayed the same although a change was announced");
        (await cli.RunAsync("compare", "a.png", "none.png")).Exit.Should().Be(2);
    }

    [UnixFact]
    public async Task AStartIntoTheMenu_IsNotAskedForItsPause_AndSaysSo()
    {
        using CliHarness cli = new();

        (int exit, string output) = await cli.RunAsync("start", "--menu", "--paused");

        exit.Should().Be(0, output);
        First(output).Should().Be(
            "AS INTENDED: the engine runs on a virtual display, in its main menu; no scene runs, so its pause was " +
            "not checked: it holds the first scene at tick 0");
        cli.Launch.Seen.Should().Contain(" --dev-bridge-paused --dev-bridge-menu\n");
        cli.Engine.Requests.Should().NotContain(request => request.Op == DevBridgeOp.SimState);

        (exit, output) = await cli.RunAsync("status");
        exit.Should().Be(0, output);
        output.Should().Contain("no scene runs, 0 started so far, health normal\n");
        JsonElement scene = (await cli.JsonAsync(0, "status")).GetProperty("result").GetProperty("scene");
        scene.GetProperty("running").GetBoolean().Should().BeFalse();
        scene.GetProperty("started").GetInt32().Should().Be(0);
        (exit, output) = await cli.RunAsync("step");
        exit.Should().Be(2, output);
        output.Should().Contain("No scene runs");
        (exit, output) = await cli.RunAsync("stop");
        exit.Should().Be(0, output);
    }

    [UnixFact]
    public async Task AStartIntoTheMenuWithoutAPause_DoesNotSpeakOfOne()
    {
        using CliHarness cli = new();

        (int exit, string output) = await cli.RunAsync("start", "--menu");

        exit.Should().Be(0, output);
        First(output).Should().Be("AS INTENDED: the engine runs on a virtual display, in its main menu");
        (await cli.RunAsync("stop")).Exit.Should().Be(0);
    }

    /// <summary>An engine that took the flag proves nothing by that.</summary>
    [UnixFact]
    public async Task AStartIntoTheMenuThatFindsAScene_IsABreakage_AndLeavesNoEngine()
    {
        using CliHarness cli = new();
        cli.Script(engine => engine.InMenu = false);

        (int exit, string output) = await cli.RunAsync("start", "--menu");

        exit.Should().Be(1, output);
        First(output).Should().Be("BREAKAGE: the engine runs a scene and not its main menu, which it was asked for");
        output.Should().Contain("scene 1 runs, at tick 7");
        File.Exists(cli.File("engine.json")).Should().BeFalse();
    }

    [UnixFact]
    public async Task AStartIntoTheMenuThatWillNotSayWhereItIs_IsABreakage()
    {
        using CliHarness cli = new();
        cli.Script(engine => engine.On(
            DevBridgeOp.Status, (request, connection) => connection.Refuse(request, DevBridgeStatus.ErrUnsupported, "no")));

        (int exit, string output) = await cli.RunAsync("start", "--menu");

        exit.Should().Be(1, output);
        First(output).Should().Be("BREAKAGE: the engine runs and does not say whether it is in its main menu");
    }

    [UnixFact]
    public async Task ARunOfSeveralScenes_EndsAtTheTickOfTheLastOne()
    {
        using CliHarness cli = new();
        await cli.StartAsync();
        cli.Engine.Tick = 1000;
        (await cli.RunAsync("status")).Exit.Should().Be(0);
        cli.Engine.Scene = 2;
        cli.Engine.Tick = 5;

        (int exit, string output) = await cli.RunAsync("stop");

        exit.Should().Be(0, output);
        output.Should().Contain("where: the whole run, up to tick 5 of the last scene\n");
    }

    [UnixFact]
    public async Task ADegradedEngine_IsABreakage()
    {
        using CliHarness cli = new();
        cli.Script(engine => engine.On(DevBridgeOp.Status, (r, c) => c.Reply(r, FakeEngine.Utf8(FakeEngine.StatusJson(
            3, false, "degraded",
            "[{\"source\":\"mod\",\"mod\":\"mod.x\",\"fault\":\"bang\",\"tick\":2,\"advice\":\"a\"}]")))));
        await cli.StartAsync();

        (int exit, string output) = await cli.RunAsync("status");
        exit.Should().Be(1, output);
        First(output).Should().Be("BREAKAGE: the engine runs degraded");
        output.Should().Contain("mod mod.x faulted at tick 2: bang");

        (await cli.RunAsync("stop")).Exit.Should().Be(1);
    }

    [UnixFact]
    public async Task WhatTheEngineRefuses_IsWrongUse_AndDoesNotSpoilTheRun()
    {
        using CliHarness cli = new();
        cli.Script(engine => engine.On(DevBridgeOp.SimStep, (r, c) =>
            c.Refuse(r, DevBridgeStatus.ErrInvalidState, "the bridge does not hold the pause")));
        await cli.StartAsync();

        (int exit, string output) = await cli.RunAsync("step");

        exit.Should().Be(2, output);
        First(output).Should().StartWith("WRONG USE: the engine refused").And.Contain("does not hold the pause");
        (await cli.RunAsync("stop")).Exit.Should().Be(0);
    }

    [UnixFact]
    public async Task ACallWhileAnotherToolHoldsTheBridge_IsToldToTryAgain()
    {
        using CliHarness cli = new();
        await cli.StartAsync();
        BridgeResult<DevBridgeClient> other = await DevBridgeClient.ConnectAsync(cli.Engine.SocketPath);
        await using DevBridgeClient holder = other.Value!;

        (int exit, string output) = await cli.RunAsync("status", "--wait", "1");

        exit.Should().Be(2, output);
        output.Should().Contain("another tool is attached");
    }

    [UnixFact]
    public async Task ASecondStart_AndAnUnclosedRun_AreWrongUse()
    {
        using CliHarness cli = new();
        await cli.StartAsync();
        ProcessIdentity?[] processes = cli.Processes();

        (int exit, string output) = await cli.RunAsync("start");
        exit.Should().Be(2, output);
        output.Should().Contain("already running");

        cli.Launch.Exit(0);
        (await FakeLaunch.GoneAsync(processes)).Should().BeTrue();
        (await cli.RunAsync("start")).Output.Should().Contain("never closed");
        (exit, output) = await cli.RunAsync("stop");
        exit.Should().Be(1, output);
        First(output).Should().Be("BREAKAGE: the engine ended before it was asked to");
    }

    [UnixFact]
    public async Task AnEngineThatDoesNotComeUp_GivesItsVerdictAtOnce_AndKeepsNoRun()
    {
        using CliHarness cli = new();
        cli.Launch.Exit(134);

        (int exit, string output) = await cli.RunAsync("start");

        exit.Should().Be(1, output);
        First(output).Should().Be("BREAKAGE: the engine ended before the bridge opened");
        output.Should().Contain("boom");
        File.Exists(cli.File("engine.json")).Should().BeFalse();
    }

    [UnixFact]
    public async Task AFolderThatCannotRunTheGame_IsNamedInTheFirstLine_AndCanBeAnnounced()
    {
        using CliHarness cli = new();
        cli.Launch.Exit(1);

        (int exit, string output) = await cli.RunAsync("start");
        exit.Should().Be(1, output);
        First(output).Should().Be("BREAKAGE: the engine cannot start: a file is missing; unpack it");

        (exit, output) = await cli.RunAsync("start", "--expect-failure", "start-failed:file is missing");
        exit.Should().Be(3, output);
        First(output).Should().Be("EXPECTED FAILURE: the engine cannot start: a file is missing; unpack it");
        (await cli.RunAsync("start", "--expect-failure", "start-failed:no display")).Exit.Should().Be(1);
    }

    [UnixFact]
    public async Task ARunThatEndedSo_GivesTheSentenceToStatusAndStop()
    {
        using CliHarness cli = new();
        await cli.StartAsync();
        ProcessIdentity?[] processes = cli.Processes();
        cli.Launch.Exit(1);
        (await FakeLaunch.GoneAsync(processes)).Should().BeTrue();

        foreach (string command in (string[])["status", "stop"])
        {
            (int exit, string output) = await cli.RunAsync(command);
            exit.Should().Be(1, output);
            First(output).Should().Be("BREAKAGE: the engine cannot start: a file is missing; unpack it");
        }
    }

    [UnixFact]
    public async Task AnAnnouncedFailedStart_IsConfirmed()
    {
        using CliHarness cli = new();
        cli.Launch.Exit(134);

        (await cli.RunAsync("start", "--expect-failure", "start-failed:boom")).Exit.Should().Be(3);
    }

    [UnixFact]
    public async Task ALauncherWithoutTheBridge_IsAnsweredWithTheBuildCommands()
    {
        using CliHarness cli = new();
        File.WriteAllText(cli.File(LauncherLocator.LauncherDll), "");
        StringWriter output = new();
        Cli.CliContext context = new()
        {
            Output = output, CurrentDirectory = cli.State, StateDirectory = cli.State,
        };

        int exit = await Cli.CliApp.RunAsync(["start", "--launcher", cli.State], context);

        exit.Should().Be(2, output.ToString());
        output.ToString().Should().StartWith("WRONG USE: ").And.Contain("-p:DevBridge=true");
        Directory.GetDirectories(Path.Combine(cli.State, "runs")).Should().BeEmpty();
    }

    [UnixTheory]
    [InlineData("Debug", "--build=debug")]
    [InlineData("Release", "--build=Release")]
    [InlineData("Release", null)]
    public async Task Start_TakesTheBuild(string configuration, string? option)
    {
        using CliHarness cli = new();
        string release = BuiltLauncher(cli, "Release");
        string debug = BuiltLauncher(cli, "Debug");

        (int exit, string output) = await cli.RunAsync(option is null ? ["start"] : ["start", option]);

        exit.Should().Be(0, output);
        output.Should().Contain($"launcher: {(configuration == "Debug" ? debug : release)}");
        (await cli.RunAsync("stop")).Exit.Should().Be(0);
    }

    [UnixFact]
    public async Task ABuildThatIsNotThere_IsNamed_AndNothingIsStarted()
    {
        using CliHarness cli = new();
        BuiltLauncher(cli, "Release");

        (int exit, string output) = await cli.RunAsync("start", "--build", "debug");

        exit.Should().Be(2, output);
        output.Should().StartWith("WRONG USE: there is no Debug build of the Launcher").And.Contain("-c Debug");
        File.Exists(cli.File("engine.json")).Should().BeFalse();
    }

    [UnixFact]
    public async Task ABuildBesideANamedLauncher_IsRefused()
    {
        using CliHarness cli = new();
        string launcher = BuiltLauncher(cli, "Release");

        (int exit, string output) = await cli.RunAsync("start", "--build", "release", "--launcher", launcher);

        exit.Should().Be(2, output);
        output.Should().StartWith("WRONG USE: ").And.Contain("--launcher").And.Contain("build");
        File.Exists(cli.File("engine.json")).Should().BeFalse();
    }

    // A file at the place where a build puts the Launcher, in the directory the command is run in.
    private static string BuiltLauncher(CliHarness cli, string configuration)
    {
        string directory = cli.File(Path.Combine("src", "DualFrontier.Launcher", "bin", configuration, "net10.0"));
        Directory.CreateDirectory(directory);
        string dll = Path.Combine(directory, LauncherLocator.LauncherDll);
        File.WriteAllText(dll, "");
        return dll;
    }

    [UnixFact]
    public async Task AStartWhileAnotherStarts_IsRefused()
    {
        using CliHarness cli = new();
        using FileStream held = new Runs.RunStore(cli.State).LockStarts();

        (int exit, string output) = await cli.RunAsync("start");

        exit.Should().Be(2, output);
        output.Should().Contain("another `start`");
    }

    [UnixFact]
    public async Task AStateDirectoryThatOthersMayWriteInto_IsRefused_AndNotChanged()
    {
        using CliHarness cli = new();
        const UnixFileMode Open = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
            UnixFileMode.OtherWrite;
        Directory.CreateDirectory(cli.File("open"));
        File.SetUnixFileMode(cli.File("open"), Open);

        (int exit, string output) = await cli.RunAsync("start", "--state", "open");

        exit.Should().Be(2, output);
        File.GetUnixFileMode(cli.File("open")).Should().Be(Open);
    }

    [Theory]
    [InlineData("status")]
    [InlineData("stop")]
    [InlineData("frobnicate")]
    [InlineData("step", "0")]
    [InlineData("step", "ten")]
    [InlineData("status", "--ticks", "3")]
    [InlineData("status", "--zoom", "2")]
    [InlineData("read", "Position")]
    [InlineData("key")]
    [InlineData("click", "1")]
    [InlineData("move", "1", "2", "--button", "left")]
    [InlineData("read", "Position", "a:b")]
    [InlineData("compare", "a.png", "--tolerance", "300")]
    [InlineData("start", "--expect-failure", "bogus")]
    public async Task WrongUse_ChangesNothing(params string[] args)
    {
        using CliHarness cli = new();

        (int exit, string output) = await cli.RunAsync(args);

        exit.Should().Be(2, output);
        First(output).Should().StartWith("WRONG USE: ");
        File.Exists(cli.File("engine.json")).Should().BeFalse();
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("help")]
    [InlineData("-h")]
    public async Task Help_ShowsEveryCommandAndExamples(string how)
    {
        using CliHarness cli = new();

        (int exit, string output) = await cli.RunAsync(how);

        exit.Should().Be(0);
        foreach (string command in (string[])
                 ["start", "status", "shot", "pause", "resume", "step", "camera", "key", "move", "click", "wheel", "components", "entities", "read",
                     "log", "compare", "stop"])
        {
            output.Should().Contain(command);
        }

        output.Should().Contain("EXAMPLES").And.Contain("df-devbridge start --paused");
    }
}
