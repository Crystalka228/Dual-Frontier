using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Runs;
using DualFrontier.DevBridge.Client.Tests;
using DualFrontier.DevBridge.Client.Tests.Fakes;

namespace DualFrontier.DevBridge.Mcp.Tests;

/// <summary>
/// The first line of an answer never says better than what was seen, and what one answer has shown is still
/// there at the end of the run, however it ends.
/// </summary>
public sealed class ServerTruthTests
{
    private static string VerdictOf(McpHarness mcp, string session)
        => File.ReadAllText(Path.Combine(mcp.State, "runs", session, "verdict.txt"));


    [UnixFact]
    public async Task TheCatalogue_NamesTheBuildsTheToolTakes_AndNoOther()
    {
        using McpHarness mcp = new();
        await mcp.StartServerAsync();

        JsonNode listed = await mcp.RequestAsync("tools/list", new JsonObject());
        JsonNode start = listed["result"]!["tools"]!.AsArray().Single(t => t!["name"]!.GetValue<string>() == "game_start")!;
        JsonNode build = start["inputSchema"]!["properties"]!["build"]!;

        build["type"]!.GetValue<string>().Should().Be("string");
        build["description"]!.GetValue<string>().Should().Contain("debug").And.Contain("release")
            .And.Contain("The mods of the scene can be restarted in a Debug build only.");
        (await mcp.StartGameAsync(new { build = "profile" })).Reply.First.Should()
            .Be("WRONG USE: a build is Debug or Release, not \"profile\"");
        foreach (string word in (string[])["debug", "release"])
        {
            (string session, ToolReply reply) = await mcp.StartGameAsync(new { build = word });
            reply.First.Should().StartWith("AS INTENDED: ");
            await mcp.CallAsync("game_stop", new { session });
        }
    }

    [UnixFact]
    public async Task ASecondFailureOfTheAnnouncedKind_IsABreakage_ThereAndAtTheStop()
    {
        using McpHarness mcp = new()
        {
            Prepare = engine =>
            {
                engine.On(DevBridgeOp.CameraGet, (r, c) => c.Refuse(r, DevBridgeStatus.FailProvider, "reader broke"));
                engine.On(DevBridgeOp.FrameCapture, (r, c) => c.Refuse(r, DevBridgeStatus.FailProvider, "device lost"));
            },
        };
        await mcp.StartServerAsync();
        (string session, _) = await mcp.StartGameAsync(new { expect_failure = "bridge-failed:reader broke" });

        (await mcp.CallAsync("camera", new { session })).First.Should().StartWith("EXPECTED FAILURE: ");
        (await mcp.CallAsync("screenshot", new { session })).First.Should().StartWith("BREAKAGE: ");
        ToolReply reply = await mcp.CallAsync("game_stop", new { session });

        reply.IsError.Should().BeTrue();
        reply.First.Should().Be("BREAKAGE: the bridge failed inside the engine");
        VerdictOf(mcp, session).Should().StartWith("BREAKAGE: ").And.Contain("device lost");
    }

    [UnixFact]
    public async Task AStopThatWasCancelled_HasStillAskedForTheEnd()
    {
        using McpHarness mcp = new();
        await mcp.StartServerAsync();
        (string session, _) = await mcp.StartGameAsync();
        ProcessIdentity? engine = mcp.Processes(session)[0];
        using ManualResetEventSlim asked = new();
        mcp.Engine.Quit = asked.Set;
        int call = await mcp.SendCallAsync("game_stop", new { session });
        asked.Wait(TimeSpan.FromMinutes(2)).Should().BeTrue();

        await mcp.CancelAsync(call);
        mcp.Exit(0);
        (await FakeLaunch.GoneAsync(engine)).Should().BeTrue();
        ToolReply reply = await mcp.CallAsync("game_stop", new { session });

        // The stop may have seen the end before it saw that it was cancelled.
        if (reply.Text.Contains("no engine is running", StringComparison.Ordinal))
        {
            VerdictOf(mcp, session).Should().StartWith("AS INTENDED: the engine stopped when asked");
            return;
        }

        reply.First.Should().Be("AS INTENDED: the engine stopped when asked");
    }

    [UnixFact]
    public async Task TheClientLeavingDuringAStop_LeavesATrueVerdict()
    {
        using McpHarness mcp = new();
        await mcp.StartServerAsync();
        (string session, _) = await mcp.StartGameAsync();
        using ManualResetEventSlim asked = new();
        mcp.Engine.Quit = asked.Set;
        await mcp.SendCallAsync("game_stop", new { session });
        asked.Wait(TimeSpan.FromMinutes(2)).Should().BeTrue();

        Task<int> closed = mcp.CloseAsync();
        await Task.Delay(300);
        mcp.Exit(0);

        (await closed).Should().Be(0);
        VerdictOf(mcp, session).Should().StartWith("AS INTENDED: the engine stopped when asked");
    }

    [UnixFact]
    public async Task AnEngineKilledFromOutside_DoesNotConfirmAnAnnouncedCrash()
    {
        using McpHarness mcp = new();
        await mcp.StartServerAsync();
        (string session, _) = await mcp.StartGameAsync(new { expect_failure = "engine-crashed" });
        ProcessIdentity engine = mcp.Processes(session)[0]!.Value;
        engine.Kill();
        (await FakeLaunch.GoneAsync(engine)).Should().BeTrue();

        (await mcp.CallAsync("status", new { session })).First.Should().Be("BREAKAGE: the engine was killed from outside");
        (await mcp.CallAsync("game_stop", new { session })).First.Should().Be("BREAKAGE: the engine was killed from outside");
    }

    [UnixFact]
    public async Task AnAnnouncedHang_IsConfirmedByEveryToolAndAtTheStop()
    {
        using McpHarness mcp = new();
        await mcp.StartServerAsync("--wait", "2");
        (string session, _) = await mcp.StartGameAsync(new { expect_failure = "engine-hung" });
        foreach (DevBridgeOp op in new[] { DevBridgeOp.Status, DevBridgeOp.LogTail, DevBridgeOp.FrameCapture })
        {
            mcp.Engine.On(op, (_, _) => { });
        }

        (await mcp.CallAsync("status", new { session })).First.Should().Be("EXPECTED FAILURE: the engine stopped answering");
        ToolReply reply = await mcp.CallAsync("log_tail", new { session });
        reply.First.Should().Be("EXPECTED FAILURE: the engine stopped answering");
        reply.Text.Should().Contain("\n[Mod:a] loaded");
        reply = await mcp.CallAsync("game_stop", new { session });

        reply.First.Should().Be("EXPECTED FAILURE: the engine stopped answering");
        reply.Text.Should().Contain("ended: killed by this tool");
    }

    [UnixFact]
    public async Task AHangOfTheWholeEngine_IsOneFailure_AlsoWhenASteppingToolMeetsItFirst()
    {
        using McpHarness mcp = new();
        await mcp.StartServerAsync("--wait", "2");
        (string session, _) = await mcp.StartGameAsync(new { expect_failure = "engine-hung" });
        foreach (DevBridgeOp op in new[] { DevBridgeOp.SimState, DevBridgeOp.FrameCapture, DevBridgeOp.Status })
        {
            mcp.Engine.On(op, (_, _) => { });
        }

        (await mcp.CallAsync("sim_step", new { session, ticks = 5 })).First.Should().Be("EXPECTED FAILURE: the engine stopped answering");
        (await mcp.CallAsync("screenshot", new { session })).First.Should().Be("EXPECTED FAILURE: the engine stopped answering");
        (await mcp.CallAsync("game_stop", new { session })).First.Should().Be("EXPECTED FAILURE: the engine stopped answering");
    }

    [UnixFact]
    public async Task TwoToolsThatHangWhileTheBridgeAnswers_AreTwoFailures()
    {
        using McpHarness mcp = new();
        await mcp.StartServerAsync("--wait", "2");
        (string session, _) = await mcp.StartGameAsync(new { expect_failure = "engine-hung" });
        mcp.Engine.On(DevBridgeOp.SimState, (_, _) => { });
        mcp.Engine.On(DevBridgeOp.CameraGet, (_, _) => { });

        (await mcp.CallAsync("sim_step", new { session, ticks = 5 })).First.Should().StartWith("EXPECTED FAILURE: ");
        (await mcp.CallAsync("status", new { session })).First.Should().StartWith("AS INTENDED: ");
        (await mcp.CallAsync("camera", new { session })).First.Should().Be("BREAKAGE: the engine stopped answering");
        (await mcp.CallAsync("game_stop", new { session })).First.Should().Be("BREAKAGE: the engine stopped answering");
    }

    [UnixFact]
    public async Task AnAnnouncedHangThatOnlyTheEndOfTheServerMeets_IsConfirmed()
    {
        using McpHarness mcp = new();
        await mcp.StartServerAsync();
        (string session, _) = await mcp.StartGameAsync(new { expect_failure = "engine-hung" });
        mcp.Engine.On(DevBridgeOp.FrameCapture, (_, _) => { });

        (await mcp.CloseAsync()).Should().Be(0);

        VerdictOf(mcp, session).Should().StartWith("EXPECTED FAILURE: the engine stopped answering");
    }

    [UnixFact]
    public async Task AStepThatRanFewerTicks_IsABreakage()
    {
        using McpHarness mcp = new();
        await mcp.StartServerAsync();
        (string session, _) = await mcp.StartGameAsync();
        mcp.Engine.On(DevBridgeOp.SimStep, (r, c) => c.Reply(r, FakeEngine.Sim(17, 3, 10)));

        ToolReply reply = await mcp.CallAsync("sim_step", new { session, ticks = 60 });

        reply.IsError.Should().BeTrue();
        reply.First.Should().Be("BREAKAGE: the step ran 10 of 60 ticks");
        reply.Text.Should().Contain("tick 7 before, 17 after");
    }

    [UnixFact]
    public async Task AStartThatIsNotPaused_IsABreakage_AndTheSessionStaysForTheCause()
    {
        using McpHarness mcp = new()
        {
            Prepare = engine => engine.On(DevBridgeOp.SimState, (r, c) => c.Refuse(r, DevBridgeStatus.CondBusy, "mods")),
        };
        await mcp.StartServerAsync();

        (string session, ToolReply reply) = await mcp.StartGameAsync();

        reply.First.Should().Be("BREAKAGE: the engine runs and does not say whether it is paused");
        (await mcp.CallAsync("log_tail", new { session })).First.Should().StartWith("AS INTENDED: ");
        (await mcp.CallAsync("game_stop", new { session })).First.Should().Be(reply.First);
    }

    [UnixFact]
    public async Task AFileThatCannotBeWritten_ChangesNoVerdict()
    {
        using McpHarness mcp = new();
        await mcp.StartServerAsync();
        (string session, _) = await mcp.StartGameAsync();
        string run = Path.Combine(mcp.State, "runs", session);
        Directory.CreateDirectory(Path.Combine(run, "verdict.txt"));
        Directory.CreateDirectory(Path.Combine(run, "last-frame.png.partial"));
        mcp.Engine.Quit = () => mcp.Exit(134);

        ToolReply reply = await mcp.CallAsync("screenshot", new { session });
        reply.First.Should().Be("AS INTENDED: a picture was taken");
        reply.Text.Should().Contain("NOT WRITTEN: the picture is not at ");
        reply.Images.Should().ContainSingle();
        reply = await mcp.CallAsync("game_stop", new { session });

        reply.First.Should().Be("BREAKAGE: the engine crashed");
        reply.Text.Should().Contain("NOT WRITTEN: the verdict is not at ");
    }

    [UnixFact]
    public async Task TheLastPictureOfARunThatDies_StandsInItsVerdict()
    {
        using McpHarness mcp = new();
        await mcp.StartServerAsync();
        (string session, _) = await mcp.StartGameAsync();
        await mcp.CallAsync("screenshot", new { session });
        ProcessIdentity? engine = mcp.Processes(session)[0];
        mcp.Exit(134);
        (await FakeLaunch.GoneAsync(engine)).Should().BeTrue();

        ToolReply reply = await mcp.CallAsync("game_stop", new { session });

        string kept = Path.Combine(mcp.State, "runs", session, "last-frame.png");
        reply.Text.Should().Contain($"last frame: {kept}");
        File.Exists(kept).Should().BeTrue();
    }

    [UnixFact]
    public async Task TwoCallsAtOnce_AreServedOneAfterTheOther()
    {
        using McpHarness mcp = new();
        await mcp.StartServerAsync();
        (string session, _) = await mcp.StartGameAsync();
        int open = 0, most = 0;
        mcp.Engine.On(DevBridgeOp.CameraGet, (request, connection) =>
        {
            most = Math.Max(most, Interlocked.Increment(ref open));
            _ = Task.Run(async () =>
            {
                // Long enough for a second call to come in, if one is let through.
                await Task.Delay(700);
                Interlocked.Decrement(ref open);
                connection.Reply(request, FakeEngine.Camera(1, 2, 3));
            });
        });

        int first = await mcp.SendCallAsync("camera", new { session });
        int second = await mcp.SendCallAsync("camera", new { session });

        (await mcp.AnswerAsync(first)).First.Should().StartWith("AS INTENDED: ");
        (await mcp.AnswerAsync(second)).First.Should().StartWith("AS INTENDED: ");
        most.Should().Be(1);
    }

    [UnixFact]
    public async Task AStartBesideOneOfTheCommandLine_IsRefused()
    {
        using McpHarness mcp = new() { ServeSocket = false };
        await mcp.StartServerAsync("--start-timeout", "20");
        using FileStream held = new RunStore(mcp.State).LockStarts();

        ToolReply reply = (await mcp.StartGameAsync()).Reply;

        reply.First.Should().StartWith("WRONG USE: another `start` is going on");
    }

    [UnixFact]
    public async Task AServerThatIsAskedToEnd_ClosesItsRunWithAVerdict()
    {
        using McpHarness mcp = new();
        await mcp.StartServerAsync();
        (string session, _) = await mcp.StartGameAsync();
        ProcessIdentity?[] processes = mcp.Processes(session);

        using Process kill = Process.Start("kill", ["-TERM", mcp.Server.Id.ToString()]);
        await mcp.Server.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(2));

        FakeLaunch.Alive(processes).Should().BeEmpty();
        VerdictOf(mcp, session).Should().StartWith("AS INTENDED: the engine stopped when asked");
    }

    [UnixFact]
    public async Task RunsOfTheCommandLine_DoNotRemoveTheDirectoryOfTheServersEngine()
    {
        using McpHarness mcp = new();
        await mcp.StartServerAsync();
        (string session, _) = await mcp.StartGameAsync();
        RunStore commandLine = new(mcp.State);
        for (int i = 0; i < 12; i++)
        {
            commandLine.NewRun();
        }

        (await mcp.CallAsync("screenshot", new { session })).First.Should().Be("AS INTENDED: a picture was taken");
        (await mcp.CallAsync("game_stop", new { session })).First.Should().Be("AS INTENDED: the engine stopped when asked");
    }
}
