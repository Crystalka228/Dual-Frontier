using System;
using System.IO;
using System.Threading.Tasks;
using AwesomeAssertions;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Tests;
using DualFrontier.DevBridge.Client.Tests.Fakes;

namespace DualFrontier.DevBridge.Mcp.Tests;

/// <summary>The corners: a broken connection, a hung engine, a link among the references, a bad start.</summary>
public sealed class EdgeTests
{
    [UnixFact]
    public async Task AConnectionThatBreaksWhileTheEngineRuns_IsSaidOnce_AndTheNextCallAttachesAgain()
    {
        using McpHarness mcp = new();
        await mcp.StartServerAsync();
        (string session, _) = await mcp.StartGameAsync();
        mcp.Engine.On(DevBridgeOp.CameraGet, (_, connection) => connection.Close());

        ToolReply reply = await mcp.CallAsync("camera", new { session });

        reply.First.Should().Be("BREAKAGE: the connection to the engine ended and the engine still runs");
        reply = await mcp.CallAsync("sim_pause", new { session, paused = true });
        reply.First.Should().StartWith("AS INTENDED: paused");
    }

    [UnixFact]
    public async Task ABridgeHeldByAnotherTool_IsSaid_AndNoOlderFailureIsToldInItsPlace()
    {
        using McpHarness mcp = new();
        await mcp.StartServerAsync("--wait", "2");
        (string session, _) = await mcp.StartGameAsync();
        mcp.Engine.On(DevBridgeOp.CameraGet, (_, connection) =>
        {
            mcp.Engine.TurnAway = int.MaxValue;
            connection.Close();
        });
        (await mcp.CallAsync("camera", new { session })).First.Should().StartWith("BREAKAGE: the connection");

        ToolReply reply = await mcp.CallAsync("status", new { session });

        reply.Text.Should().StartWith("WRONG USE: ").And.Contain("another tool is attached");
        mcp.Engine.TurnAway = 0;
    }

    [UnixFact]
    public async Task AHungEngineIsKilledWhenTheClientGoesAway_AndTheRunGetsItsVerdict()
    {
        using McpHarness mcp = new();
        await mcp.StartServerAsync();
        (string session, _) = await mcp.StartGameAsync();
        ProcessIdentity?[] processes = mcp.Processes(session);
        mcp.Engine.On(DevBridgeOp.FrameCapture, (_, _) => { });

        (await mcp.CloseAsync()).Should().Be(0);

        (await FakeLaunch.GoneAsync(processes)).Should().BeTrue();
        File.ReadAllText(Path.Combine(mcp.State, "runs", session, "verdict.txt"))
            .Should().StartWith("BREAKAGE: the engine stopped answering")
            .And.Contain("where: taking the last picture");
    }

    [UnixFact]
    public async Task AReferenceThatIsALink_IsRefused_AndAGivenDirectoryKeepsItsMode()
    {
        using McpHarness mcp = new();
        string shared = mcp.At("pictures");
        Directory.CreateDirectory(shared);
        UnixFileMode before = File.GetUnixFileMode(shared);
        File.WriteAllText(mcp.At("outside.png"), "keep me");
        File.CreateSymbolicLink(Path.Combine(shared, "out.png"), mcp.At("outside.png"));
        File.CreateSymbolicLink(Path.Combine(shared, "beside.png.partial"), mcp.At("outside.png"));
        await mcp.StartServerAsync("--references", shared);
        (string session, _) = await mcp.StartGameAsync();

        foreach (string name in new[] { "out", "beside" })
        {
            ToolReply reply = await mcp.CallAsync("frame_compare", new { session, reference = name, save_reference = true });
            reply.Text.Should().StartWith("WRONG USE: ").And.Contain("is a link");
        }

        File.ReadAllText(mcp.At("outside.png")).Should().Be("keep me");
        (await mcp.CallAsync("frame_compare", new { session, reference = "in", save_reference = true }))
            .First.Should().Be("AS INTENDED: the reference in.png was saved");
        File.GetUnixFileMode(shared).Should().Be(before);
    }

    [UnixFact]
    public async Task ALauncherThatIsNotThere_IsSaidWithTheBuildCommands()
    {
        using McpHarness mcp = new() { ScriptedEngine = false };
        await mcp.StartServerAsync("--launcher", mcp.At("nowhere"));

        ToolReply reply = await mcp.CallAsync("game_start");

        reply.IsError.Should().BeTrue();
        reply.Text.Should().StartWith("WRONG USE: there is no Launcher at ").And.Contain("-p:DevBridge=true");
    }
}
