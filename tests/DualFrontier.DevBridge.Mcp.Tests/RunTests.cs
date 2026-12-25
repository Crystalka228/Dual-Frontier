using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using AwesomeAssertions;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Imaging;
using DualFrontier.DevBridge.Client.Runs;
using DualFrontier.DevBridge.Client.Tests;
using DualFrontier.DevBridge.Client.Tests.Fakes;

namespace DualFrontier.DevBridge.Mcp.Tests;

/// <summary>Whole runs through the tools, against scripts and a fake engine.</summary>
public sealed class RunTests
{
    private static FrameImage Png(McpHarness mcp, byte[] bytes)
    {
        string path = mcp.At("got.png");
        File.WriteAllBytes(path, bytes);
        return FrameImage.LoadPng(path);
    }

    [UnixFact]
    public async Task GameStart_TakesTheBuild()
    {
        using McpHarness mcp = new() { ScriptedEngine = false };
        foreach (string configuration in (string[])["Release", "Debug"])
        {
            string directory = mcp.At(Path.Combine("src", "DualFrontier.Launcher", "bin", configuration, "net10.0"));
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "DualFrontier.Launcher.dll"), "");
        }

        await mcp.StartServerAsync();

        // A Launcher without the bridge is refused by its path, which shows the one that was chosen.
        foreach ((object arguments, string configuration) in new (object, string)[]
                 {
                     (new { build = "debug" }, "Debug"),
                     (new { build = "RELEASE" }, "Release"),
                     (new { }, "Release"),
                 })
        {
            ToolReply reply = (await mcp.StartGameAsync(arguments)).Reply;
            reply.First.Should().StartWith("WRONG USE: the Launcher at ").And.Contain($"/bin/{configuration}/net10.0/")
                .And.Contain("without the development bridge");
        }
    }

    [UnixFact]
    public async Task GameStart_WithABuildBesideTheServersLauncher_IsRefused()
    {
        using McpHarness mcp = new() { ScriptedEngine = false };
        File.WriteAllText(mcp.At("DualFrontier.Launcher.dll"), "");
        await mcp.StartServerAsync("--launcher", mcp.At("DualFrontier.Launcher.dll"));

        ToolReply reply = (await mcp.StartGameAsync(new { build = "debug" })).Reply;

        reply.First.Should().StartWith("WRONG USE: --launcher names a Launcher and a build chooses one");
    }

    // Without a Launcher in the folder it is run in, the server looks from the folder of its own files. This one runs
    // from a copy inside a repository of the test's own, which holds a Release build and no other, so that what the
    // repository of the tests has built plays no part.
    [UnixFact]
    public async Task GameStart_WithABuildThatIsNotThere_IsRefused()
    {
        using TempDirectory repository = new();
        string release = repository.File(Path.Combine("src", "DualFrontier.Launcher", "bin", "Release", "net10.0"));
        Directory.CreateDirectory(release);
        File.WriteAllText(Path.Combine(release, "DualFrontier.Launcher.dll"), "");
        string server = Directory.CreateDirectory(repository.File("server")).FullName;
        foreach (string file in Directory.GetFiles(AppContext.BaseDirectory)
                     .Where(f => Path.GetExtension(f) is ".dll" or ".json"))
        {
            File.Copy(file, Path.Combine(server, Path.GetFileName(file)));
        }

        string reply = await AskOnceAsync(server, repository.Path, "game_start", new JsonObject { ["build"] = "debug" });

        reply.Should().StartWith("WRONG USE: there is no Debug build of the Launcher");
    }

    // The harness starts the server from the folder of the tests; this is one call of one from another folder.
    private static async Task<string> AskOnceAsync(string server, string workingDirectory, string tool, JsonObject arguments)
    {
        ProcessStartInfo start = new(DotnetHost.Path)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            WorkingDirectory = workingDirectory,
        };
        start.ArgumentList.Add(Path.Combine(server, "DualFrontier.DevBridge.Mcp.dll"));
        start.ArgumentList.Add("--state");
        start.ArgumentList.Add(Path.Combine(workingDirectory, "state"));
        start.Environment.Remove(LauncherLocator.Variable);
        using Process process = Process.Start(start)!;
        try
        {
            foreach (JsonObject message in (JsonObject[])
                     [
                         new()
                         {
                             ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "initialize",
                             ["params"] = new JsonObject
                             {
                                 ["protocolVersion"] = "2025-06-18", ["capabilities"] = new JsonObject(),
                                 ["clientInfo"] = new JsonObject { ["name"] = "test", ["version"] = "1" },
                             },
                         },
                         new() { ["jsonrpc"] = "2.0", ["method"] = "notifications/initialized" },
                         new()
                         {
                             ["jsonrpc"] = "2.0", ["id"] = 2, ["method"] = "tools/call",
                             ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = arguments },
                         },
                     ])
            {
                await process.StandardInput.WriteLineAsync(message.ToJsonString());
            }

            await process.StandardInput.FlushAsync();
            for (int line = 0; line < 100; line++)
            {
                string read = await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromMinutes(3))
                    ?? throw new InvalidOperationException("the server ended before it answered the call");
                JsonNode message = JsonNode.Parse(read)!;
                if (message["id"]?.GetValue<int>() == 2)
                {
                    return message["result"]!["content"]![0]!["text"]!.GetValue<string>();
                }
            }

            throw new InvalidOperationException("the server did not answer the call");
        }
        finally
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(1));
        }
    }

    [UnixFact]
    public async Task GameStart_NamesTheLauncherItStarted()
    {
        using McpHarness mcp = new() { ScriptedEngine = false, ServeSocket = false };
        string directory = mcp.At(Path.Combine("src", "DualFrontier.Launcher", "bin", "Debug", "net10.0"));
        Directory.CreateDirectory(directory);
        string dll = Path.Combine(directory, "DualFrontier.Launcher.dll");
        File.WriteAllText(dll, "");
        File.WriteAllText(Path.ChangeExtension(dll, ".deps.json"), "{\"DualFrontier.DevBridge/1.0.0\":{}}");
        await mcp.StartServerAsync();

        // The file is no program, so the engine ends at once: the answer still says which one it was.
        ToolReply reply = (await mcp.StartGameAsync(new { build = "debug" })).Reply;

        reply.First.Should().StartWith("BREAKAGE: ");
        reply.Text.Should().Contain($"launcher: {dll}");
    }

    [UnixFact]
    public async Task AWholeRun_AnswersEveryTool_AndEndsAsIntended()
    {
        using McpHarness mcp = new();
        await mcp.StartServerAsync();

        (string session, ToolReply reply) = await mcp.StartGameAsync();
        reply.IsError.Should().BeFalse(reply.Text);
        reply.First.Should().Be("AS INTENDED: the engine runs on a virtual display, paused at tick 7");
        reply.Text.Should().Contain("display: :7, the software driver").And.Contain("contract 1.2");
        mcp.Engine.Requests.Should().Contain(r => r.Op == DevBridgeOp.SimState);
        File.ReadAllText(mcp.At("args")).Should().Contain("--dev-bridge-paused");
        ProcessIdentity?[] processes = mcp.Processes(session);
        FakeLaunch.Alive(processes).Should().HaveCount(2);

        reply = await mcp.CallAsync("status", new { session });
        reply.First.Should().StartWith("AS INTENDED: ");
        reply.Text.Should().Contain("scene 1 runs: tick 7, paused, health normal\n").And.Contain("mod.core 1.0.0 active").And.Contain("phase 0  Needs");

        reply = await mcp.CallAsync("sim_step", new { session, ticks = 30 });
        reply.First.Should().Be("AS INTENDED: stepped: ran 30 ticks, tick 37, paused by the bridge");
        reply.Text.Should().Contain("tick 7 before, 37 after");

        (await mcp.CallAsync("sim_pause", new { session, paused = false })).First
            .Should().Be("AS INTENDED: released the pause: tick 37, running");
        (await mcp.CallAsync("sim_pause", new { session, paused = true })).First.Should().Contain("paused by the bridge");

        reply = await mcp.CallAsync("camera", new { session });
        reply.First.Should().Be("AS INTENDED: the camera was read");
        reply.Text.Should().Contain("zoom 2, window 1280x720");
        reply = await mcp.CallAsync("camera", new { session, x = -3.5 });
        reply.First.Should().Be("AS INTENDED: the camera was moved");
        reply.Text.Should().Contain("x -3.5, y 20, zoom 2");

        reply = await mcp.CallAsync("key_send", new { session, key = "F10", modifiers = "control", count = 2 });
        reply.First.Should().Be("AS INTENDED: the key F10 was sent");
        reply.Text.Should().Contain("2 events, 0 taken; nothing that takes input is open");
        reply = await mcp.CallAsync("mouse_send", new { session, action = "click", x = 1100, y = 640, button = "right" });
        reply.First.Should().Be("AS INTENDED: the mouse was clicked");
        reply.Text.Should().Contain("3 events, 3 taken");
        (await mcp.CallAsync("mouse_send", new { session, action = "move", x = 1, y = 2 })).First
            .Should().Be("AS INTENDED: the mouse was moved");
        (await mcp.CallAsync("mouse_send", new { session, action = "wheel", x = 1, y = 2, notches = -3 })).First
            .Should().Be("AS INTENDED: the wheel was turned");

        (await mcp.CallAsync("entities_query", new { session })).Text.Should()
            .Contain("51 entities").And.Contain("Game.PositionComponent").And.Contain("50 rows");
        (await mcp.CallAsync("entities_query", new { session, component = "Position", limit = 2 })).Text.Should()
            .Contain("12 entities hold Position").And.Contain("5:3");
        (await mcp.CallAsync("component_read", new { session, entity = "3:2", component = "Position" })).Text.Should()
            .Contain("\"X\": 4");
        (await mcp.CallAsync("log_tail", new { session, contains = "Mod" })).Text.Should().Contain("[Mod:b] loaded");

        reply = await mcp.CallAsync("screenshot", new { session });
        reply.First.Should().Be("AS INTENDED: a picture was taken");
        reply.Text.Should().Contain("tick 37").And.Contain("frame 100").And.Contain("2x2");
        Png(mcp, reply.Images.Should().ContainSingle().Subject).Width.Should().Be(2);

        reply = await mcp.CallAsync("frame_compare", new { session, reference = "here" });
        reply.IsError.Should().BeTrue();
        reply.Text.Should().StartWith("WRONG USE: ").And.Contain("save_reference");

        reply = await mcp.CallAsync("frame_compare", new { session, reference = "here", save_reference = true });
        reply.First.Should().Be("AS INTENDED: the reference here.png was saved");
        File.Exists(Path.Combine(mcp.State, "references", "here.png")).Should().BeTrue();
        reply.Images.Should().ContainSingle();

        reply = await mcp.CallAsync("frame_compare", new { session, reference = "here.png" });
        reply.First.Should().StartWith("AS INTENDED: the pictures match");

        mcp.Engine.On(DevBridgeOp.FrameCapture, (request, connection) =>
        {
            byte[] frame = FakeEngine.Frame(2, 2, 37, 101, DevBridgeContract.FormatBgra8Srgb);
            frame[^8] ^= 0xFF;
            connection.Reply(request, frame);
        });
        reply = await mcp.CallAsync("frame_compare", new { session, reference = "here", expect_difference = true });
        reply.First.Should().StartWith("AS INTENDED: the pictures differ, as announced: 1 pixels differ");
        reply.IsError.Should().BeFalse(reply.Text);
        reply.Text.Should().Contain("1 pixels differ").And.Contain("frame 101");
        reply.Images.Should().ContainSingle();

        reply = await mcp.CallAsync("game_stop", new { session });
        reply.First.Should().Be("AS INTENDED: the engine stopped when asked");
        reply.Text.Should().Contain("exit code: 0").And.Contain("ended: cleanly").And.Contain("| [Mod:a] loaded");
        mcp.Engine.Requests.Should().Contain(r => r.Op == DevBridgeOp.Quit);
        (await FakeLaunch.GoneAsync(processes)).Should().BeTrue();
        File.ReadAllText(Path.Combine(mcp.State, "runs", session, "verdict.txt")).Should().StartWith("AS INTENDED");

        (await mcp.CallAsync("status", new { session })).Text.Should().Contain("no engine is running");
        (await mcp.CloseAsync()).Should().Be(0);
    }

    /// <summary>The server starts paused when it is not told otherwise, also into the menu.</summary>
    [UnixFact]
    public async Task AStartIntoTheMenu_IsNotAskedForItsPause_AndSaysSo()
    {
        using McpHarness mcp = new();
        await mcp.StartServerAsync();

        (string session, ToolReply reply) = await mcp.StartGameAsync(new { menu = true });

        reply.IsError.Should().BeFalse(reply.Text);
        reply.First.Should().StartWith("AS INTENDED: ").And.Contain("in its main menu").And.Contain("its pause was not checked");
        File.ReadAllText(mcp.At("args")).Should().Contain("--dev-bridge-paused\n--dev-bridge-menu\n");
        mcp.Engine.Requests.Should().NotContain(r => r.Op == DevBridgeOp.SimState);
        (await mcp.CallAsync("status", new { session })).Text.Should().Contain("no scene runs, 0 started so far");
        reply = await mcp.CallAsync("sim_step", new { session, ticks = 1 });
        reply.First.Should().StartWith("WRONG USE: ").And.Contain("No scene runs");
        (await mcp.CallAsync("game_stop", new { session })).First.Should().StartWith("AS INTENDED: ");
    }

    [UnixFact]
    public async Task AStartIntoTheMenuThatFindsAScene_IsABreakage_AndTheSessionStaysToBeClosed()
    {
        using McpHarness mcp = new() { Prepare = engine => engine.InMenu = false };
        await mcp.StartServerAsync();

        (string session, ToolReply reply) = await mcp.StartGameAsync(new { menu = true });

        reply.First.Should().Be("BREAKAGE: the engine runs a scene and not its main menu, which it was asked for");
        (await mcp.CallAsync("game_stop", new { session })).First.Should().StartWith("BREAKAGE: ");
    }

    [UnixFact]
    public async Task APictureThatDiffers_IsABreakage_WithTheDifferenceAndCountsAtTheStop()
    {
        using McpHarness mcp = new();
        await mcp.StartServerAsync();
        (string session, _) = await mcp.StartGameAsync(new { paused = false });
        File.ReadAllText(mcp.At("args")).Should().NotContain("--dev-bridge-paused");
        await mcp.CallAsync("frame_compare", new { session, reference = "here", save_reference = true });
        mcp.Engine.On(DevBridgeOp.FrameCapture, (request, connection) =>
            connection.Reply(request, FakeEngine.Frame(4, 2, 7, 102, DevBridgeContract.FormatBgra8Srgb)));

        ToolReply reply = await mcp.CallAsync("frame_compare", new { session, reference = "here" });

        reply.IsError.Should().BeTrue();
        reply.First.Should().Be("BREAKAGE: the picture differs from the reference");
        reply.Text.Should().Contain("the sizes differ: 2x2 expected, 4x2 seen").And.Contain("why: ");
        Png(mcp, reply.Images.Should().ContainSingle().Subject).Width.Should().Be(4);

        reply = await mcp.CallAsync("game_stop", new { session });
        reply.First.Should().Be("BREAKAGE: the picture differs from the reference");
    }

    [UnixFact]
    public async Task AnAnnouncedChangeThatDoesNotCome_IsABreakage_AlsoAtTheStop()
    {
        using McpHarness mcp = new();
        await mcp.StartServerAsync();
        (string session, _) = await mcp.StartGameAsync();
        await mcp.CallAsync("frame_compare", new { session, reference = "here", save_reference = true });

        ToolReply reply = await mcp.CallAsync("frame_compare", new { session, reference = "here", expect_difference = true });

        reply.IsError.Should().BeTrue();
        reply.First.Should().Be("BREAKAGE: the picture stayed the same although a change was announced");
        (await mcp.CallAsync("game_stop", new { session })).First.Should().Be(reply.First);
    }

    [UnixFact]
    public async Task APictureIsScaledDownByAWholeFactor_AndSaysSo()
    {
        using McpHarness mcp = new()
        {
            Prepare = engine => engine.On(DevBridgeOp.FrameCapture, (request, connection) =>
                connection.Reply(request, FakeEngine.Frame(9, 6, 7, 3, DevBridgeContract.FormatRgba8Srgb))),
        };
        await mcp.StartServerAsync();
        (string session, _) = await mcp.StartGameAsync();

        ToolReply reply = await mcp.CallAsync("screenshot", new { session, max_width = 4 });

        reply.Text.Should().Contain("scaled down 3 times from 9x6").And.Contain("3x2");
        FrameImage picture = Png(mcp, reply.Images.Should().ContainSingle().Subject);
        (picture.Width, picture.Height).Should().Be((3, 2));
        // Pixels are taken as they are, never mixed: the middle of each block of three.
        picture.Rgb[..6].Should().Equal(10, 20, 200, 40, 20, 200);

        reply = await mcp.CallAsync("screenshot", new { session, max_width = 9 });
        reply.Text.Should().NotContain("scaled");
        Png(mcp, reply.Images[0]).Width.Should().Be(9);
    }

    [UnixFact]
    public async Task AnEngineThatDies_IsAnAnswerWithWhatWhereWhyAndTheLog_AndTheNextRunStarts()
    {
        using McpHarness mcp = new();
        await mcp.StartServerAsync();
        (string session, _) = await mcp.StartGameAsync();
        mcp.Engine.On(DevBridgeOp.SimStep, (_, connection) =>
        {
            mcp.Exit(134);
            connection.Close();
        });

        ToolReply reply = await mcp.CallAsync("sim_step", new { session, ticks = 5 });

        reply.IsError.Should().BeTrue();
        reply.First.Should().Be("BREAKAGE: the engine crashed");
        reply.Text.Should().Contain("where: during `sim_step`").And.Contain("why: it aborted (exit code 134")
            .And.Contain("| [FATAL] the main loop failed: boom");

        reply = await mcp.CallAsync("status", new { session });
        reply.First.Should().Be("BREAKAGE: the engine crashed");
        reply.Text.Should().Contain("game_stop");

        reply = await mcp.CallAsync("log_tail", new { session, lines = 5 });
        reply.Text.Should().Contain("[FATAL] the main loop failed: boom");

        reply = await mcp.CallAsync("game_start");
        reply.Text.Should().StartWith("WRONG USE: ").And.Contain("game_stop");

        reply = await mcp.CallAsync("game_stop", new { session });
        reply.First.Should().Be("BREAKAGE: the engine crashed");
        reply.Text.Should().Contain("exit code: 134");

        (string next, reply) = await mcp.StartGameAsync();
        reply.IsError.Should().BeFalse(reply.Text);
        next.Should().NotBe(session);
    }

    [UnixFact]
    public async Task AFailureAnnouncedAtTheStart_IsExpectedAtTheStop()
    {
        using McpHarness mcp = new();
        await mcp.StartServerAsync();
        (string session, _) = await mcp.StartGameAsync(new { expect_failure = "engine-crashed:boom" });
        ProcessIdentity? engine = mcp.Processes(session)[0];
        mcp.Exit(134);
        (await FakeLaunch.GoneAsync(engine)).Should().BeTrue();

        ToolReply reply = await mcp.CallAsync("game_stop", new { session });

        reply.IsError.Should().BeFalse(reply.Text);
        reply.First.Should().Be("EXPECTED FAILURE: the engine crashed");
    }

    [UnixFact]
    public async Task AnEngineThatEndsAtTheStart_IsABreakage_OrTheAnnouncedFailure()
    {
        using McpHarness mcp = new() { ServeSocket = false };
        mcp.WriteEngine("echo '[FATAL] no window' >&2; exit 3\n");
        await mcp.StartServerAsync();

        ToolReply reply = (await mcp.StartGameAsync()).Reply;
        reply.IsError.Should().BeTrue();
        reply.First.Should().Be("BREAKAGE: the engine ended before the bridge opened");
        reply.Text.Should().Contain("| [FATAL] no window");

        reply = (await mcp.StartGameAsync(new { expect_failure = "start-failed" })).Reply;
        reply.IsError.Should().BeFalse(reply.Text);
        reply.First.Should().StartWith("EXPECTED FAILURE: ");
    }

    [UnixFact]
    public async Task AFolderThatCannotRunTheGame_IsNamedInTheFirstLineOfTheStart()
    {
        using McpHarness mcp = new() { ServeSocket = false };
        mcp.WriteEngine("echo '[CANNOT START] a file is missing; unpack it' >&2; exit 1\n");
        await mcp.StartServerAsync();

        ToolReply reply = (await mcp.StartGameAsync()).Reply;
        reply.IsError.Should().BeTrue();
        reply.First.Should().Be("BREAKAGE: the engine cannot start: a file is missing; unpack it");

        reply = (await mcp.StartGameAsync(new { expect_failure = "start-failed:file is missing" })).Reply;
        reply.IsError.Should().BeFalse(reply.Text);
        reply.First.Should().Be("EXPECTED FAILURE: the engine cannot start: a file is missing; unpack it");
    }

    [UnixFact]
    public async Task WhenTheClientGoesAway_TheEngineItStartedIsEnded()
    {
        using McpHarness mcp = new();
        await mcp.StartServerAsync();
        (string session, _) = await mcp.StartGameAsync();
        ProcessIdentity?[] processes = mcp.Processes(session);
        FakeLaunch.Alive(processes).Should().HaveCount(2);

        (await mcp.CloseAsync()).Should().Be(0);

        mcp.Engine.Requests.Should().Contain(r => r.Op == DevBridgeOp.Quit);
        FakeLaunch.Alive(processes).Should().BeEmpty("the server ends its engine before it leaves");
        File.Exists(Path.Combine(mcp.State, "runs", session, "verdict.txt")).Should().BeTrue();
    }

    [UnixFact]
    public async Task WhenTheClientGoesAwayDuringAStart_NothingIsLeftRunning()
    {
        using McpHarness mcp = new() { ServeSocket = false };
        // Far beyond the time the test waits for the processes: only the client leaving can end them.
        await mcp.StartServerAsync("--start-timeout", "3600");
        File.Delete(mcp.At("args"));
        Task<ToolReply> start = mcp.CallAsync("game_start");
        while (!File.Exists(mcp.At("args")) && !start.IsCompleted)
        {
            await Task.Delay(20);
        }

        string run = Directory.GetDirectories(Path.Combine(mcp.State, "runs"))[0];
        ProcessIdentity?[] processes = mcp.Processes(Path.GetFileName(run));
        mcp.Server.StandardInput.Close();

        (await FakeLaunch.GoneAsync(processes)).Should().BeTrue();
        await mcp.Server.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(3));
        mcp.Server.ExitCode.Should().Be(0);
    }

    [UnixFact]
    public async Task AKilledServer_TakesItsEngineWithIt()
    {
        using McpHarness mcp = new();
        await mcp.StartServerAsync();
        (string session, _) = await mcp.StartGameAsync();
        ProcessIdentity?[] processes = mcp.Processes(session);

        mcp.Server.Kill();

        (await FakeLaunch.GoneAsync(processes)).Should().BeTrue();
    }

    [UnixFact]
    public async Task AnEngineTheCommandLineKeeps_IsNamed_AndNoSecondOneIsStarted()
    {
        using McpHarness mcp = new();
        using FakeLaunch other = new();
        EngineStart kept = await other.StartAsync();
        await using EngineRun? owned = kept.Run;
        await using DualFrontier.DevBridge.Client.DevBridgeClient? client = kept.Client;
        kept.Started.Should().BeTrue();
        RunStore store = new(mcp.State);
        store.Save(new KeptRun
        {
            RunDirectory = kept.Run!.Directory,
            KeeperPid = kept.Run.Keeper.Pid,
            KeeperStart = kept.Run.Keeper.StartTime,
        });
        await mcp.StartServerAsync();

        ToolReply reply = (await mcp.StartGameAsync()).Reply;

        reply.IsError.Should().BeTrue();
        reply.Text.Should().StartWith("WRONG USE: ").And.Contain("the command line keeps an engine")
            .And.Contain(kept.Run.Directory).And.Contain("stop");
    }
}
