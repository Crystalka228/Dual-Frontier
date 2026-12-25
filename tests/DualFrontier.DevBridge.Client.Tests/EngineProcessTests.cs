using System;
using System.IO;
using System.IO.Pipes;
using System.Threading.Tasks;
using AwesomeAssertions;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Imaging;
using DualFrontier.DevBridge.Client.Replies;
using DualFrontier.DevBridge.Client.Runs;
using DualFrontier.DevBridge.Client.Tests.Fakes;
using DualFrontier.DevBridge.Client.Verdicts;
using Xunit;

namespace DualFrontier.DevBridge.Client.Tests;

/// <summary>
/// Starting and ending processes, with shell scripts in place of the display server and the Launcher:
/// nothing needs a screen, and every wait ends on a condition, not on a time.
/// </summary>
public sealed class EngineProcessTests
{
    private static readonly TimeSpan QuitTimeout = TimeSpan.FromMinutes(2);

    private static async Task<RunClosing> StopAsync(EngineRun run, DevBridgeClient client, TimeSpan quitTimeout)
        => (await TrackedRun.Begin(run, client, null).StopAsync(client, new StopOptions { QuitTimeout = quitTimeout }))!;

    [UnixFact]
    public async Task Start_PutsTheEngineOnTheDisplayOfTheRun_WithTheBridgeOption()
    {
        using FakeLaunch fake = new();

        EngineStart start = await fake.StartAsync(fake.Options(paused: true));

        start.Started.Should().BeTrue(start.Failure?.Why ?? start.Refusal);
        await using EngineRun run = start.Run!;
        await using DevBridgeClient client = start.Client!;
        fake.Seen.Should().Contain("DISPLAY=:7\n").And.Contain("LVP=*lvp*\n").And.Contain("SW=unset\n")
            .And.Contain("WAYLAND=unset\n")
            .And.Contain($"ARGS=--dev-bridge={run.SocketPath} --dev-bridge-paused\n");
        run.DisplayNumber.Should().Be("7");
        run.EngineAlive.Should().BeTrue();
        File.GetUnixFileMode(run.Directory).Should().Be(
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    /// <summary>An engine must neither read nor change the settings of whoever sits at the computer.</summary>
    [UnixTheory]
    [InlineData(null)]
    [InlineData("of the test")]
    public async Task TheEngine_KeepsTheFilesOfAPlayerInTheRun_UnlessAnotherFolderIsNamed(string? named)
    {
        using FakeLaunch fake = new();
        string? home = named is null ? null : Path.Combine(fake.Directory, named);

        EngineStart start = await fake.StartAsync(fake.Options() with { ConfigHome = home });

        await using EngineRun run = start.Run!;
        await using DevBridgeClient client = start.Client!;
        fake.Seen.Should().Contain($"CONFIG={home ?? Path.Combine(run.Directory, "config")}\n");
    }

    [UnixFact]
    public async Task TheRealCard_IsAskedForWithThePresentationPathItNeeds()
    {
        using FakeLaunch fake = new();

        EngineStart start = await fake.StartAsync(fake.Options(gpu: true));

        await using EngineRun run = start.Run!;
        await using DevBridgeClient client = start.Client!;
        fake.Seen.Should().Contain("LVP=unset\n").And.Contain("SW=sw\n").And.NotContain("--dev-bridge-paused");
    }

    [UnixFact]
    public async Task Stop_EndsTheEngineAndTheDisplay_AsIntended()
    {
        using FakeLaunch fake = new();
        EngineStart start = await fake.StartAsync();
        EngineRun run = start.Run!;
        ProcessIdentity? engine = run.Engine, display = run.Display;

        RunClosing report = await StopAsync(run, start.Client!, QuitTimeout);
        await start.Client!.DisposeAsync();

        report.Failures.Should().BeEmpty();
        report.ExitCode.Should().Be(0);
        FrameImage.LoadPng(report.Verdict.LastFrame!).Width.Should().Be(2);
        (await FakeLaunch.GoneAsync(engine, display, run.Keeper)).Should().BeTrue();
        File.Exists(run.SocketPath).Should().BeFalse();
        report.Verdict.Kind.Should().Be(VerdictKind.AsIntended);
    }

    [UnixFact]
    public async Task ADegradedEngine_IsFoundAtTheStop()
    {
        using FakeLaunch fake = new();
        EngineStart start = await fake.StartAsync(prepare: engine => engine.On(
            Core.Interop.DevBridge.DevBridgeOp.Status,
            (r, c) => c.Reply(r, FakeEngine.Utf8(FakeEngine.StatusJson(
                3, false, "degraded",
                "[{\"source\":\"mod\",\"mod\":\"mod.x\",\"fault\":\"bang\",\"tick\":2,\"advice\":\"a\"}]")))));

        RunClosing report = await StopAsync(start.Run!, start.Client!, QuitTimeout);
        await start.Client!.DisposeAsync();

        report.Failures.Should().ContainSingle().Which.Code.Should().Be(FailureCodes.Degraded);
    }

    [UnixFact]
    public async Task AnEngineThatDiesDuringACall_IsAResultWithItsExitCodeAndItsLog()
    {
        using FakeLaunch fake = new();
        EngineStart start = await fake.StartAsync(prepare: engine => engine.On(
            Core.Interop.DevBridge.DevBridgeOp.SimStep, (r, c) =>
            {
                fake.Exit(134);
                c.Close();
            }));
        EngineRun run = start.Run!;
        ProcessIdentity? engine = run.Engine, display = run.Display;

        BridgeResult<SimState> result = await start.Client!.StepAsync(1);
        await start.Client.DisposeAsync();

        result.Outcome.Should().Be(BridgeOutcome.Lost);
        result.Loss!.ExitCode.Should().Be(134);
        result.Loss.EngineAlive.Should().BeFalse();
        result.Loss.LogTail.Should().Contain("[FATAL] the main loop failed: boom");
        (await FakeLaunch.GoneAsync(engine, display, run.Keeper)).Should().BeTrue("the display ends with the engine");
        RunFailures.Of(result, "step 1")!.Should().Match<RunFailure>(f =>
            f.Code == FailureCodes.EngineCrashed && f.Why.Contains("boom"));
        await run.CloseAsync();
    }

    [UnixFact]
    public async Task AnEngineThatDoesNotQuit_IsKilled_AndThatIsABreakage()
    {
        using FakeLaunch fake = new();
        File.WriteAllText(Path.Combine(fake.Directory, "ignore-term"), "");
        EngineStart start = await fake.StartAsync(prepare: engine => engine.Quit = () => { });
        EngineRun run = start.Run!;
        ProcessIdentity? engine = run.Engine, display = run.Display;

        RunClosing report = await StopAsync(run, start.Client!, TimeSpan.FromSeconds(1));
        await start.Client!.DisposeAsync();

        report.Failures.Should().ContainSingle().Which.Code.Should().Be(FailureCodes.EngineKilled);
        (await FakeLaunch.GoneAsync(engine, display, run.Keeper)).Should().BeTrue();
    }

    [UnixFact]
    public async Task AToolThatDiesBeforeItReleasesTheEngine_LeavesNothingBehind()
    {
        using FakeLaunch first = new();
        using FakeLaunch second = new();
        EngineStart abandoned = await first.StartAsync();
        EngineStart other = await second.StartAsync();
        EngineRun run = abandoned.Run!;
        ProcessIdentity? engine = run.Engine, display = run.Display;

        // What the death of the owner does to its keeper. The second run was started while the pipe of
        // the first was open: its keeper must not hold that pipe.
        run.CloseOwnerPipe();

        (await FakeLaunch.GoneAsync(engine, display, run.Keeper)).Should().BeTrue();
        other.Run!.EngineAlive.Should().BeTrue();
        await abandoned.Client!.DisposeAsync();
        await other.Client!.DisposeAsync();
        await other.Run.DisposeAsync();
    }

    [UnixFact]
    public async Task AnEngineThatIgnoresTheEndOfItsOwner_IsKilled_AndItsEndIsStillWritten()
    {
        using FakeLaunch fake = new();
        File.WriteAllText(Path.Combine(fake.Directory, "ignore-term"), "");
        EngineStart start = await fake.StartAsync();
        EngineRun run = start.Run!;
        ProcessIdentity? engine = run.Engine, display = run.Display;

        run.CloseOwnerPipe();

        (await FakeLaunch.GoneAsync(engine, display, run.Keeper)).Should().BeTrue();
        run.ExitCode.Should().Be(ExitWords.Killed);
        await start.Client!.DisposeAsync();
    }

    // A signal that interrupts the wait of the keeper can cost the exit code, so none may reach it but the last.
    [UnixFact]
    public async Task TheSignalThatEndsTheGroup_IsIgnoredByTheKeeper_AndNotByWhatItStarted()
    {
        using FakeLaunch fake = new();
        EngineStart start = await fake.StartAsync();
        await using EngineRun run = start.Run!;
        await using DevBridgeClient client = start.Client!;

        foreach (int signal in (int[])[1, 15])
        {
            IsIgnored(run.Keeper, signal).Should().BeTrue($"signal {signal} at the keeper");
            IsIgnored(run.Engine!.Value, signal).Should().BeFalse($"signal {signal} at the engine");
            IsIgnored(run.Display!.Value, signal).Should().BeFalse($"signal {signal} at the display");
        }

        static bool IsIgnored(ProcessIdentity process, int signal)
        {
            string line = Array.Find(
                File.ReadAllLines($"/proc/{process.Pid}/status"), l => l.StartsWith("SigIgn:", StringComparison.Ordinal))!;
            return (Convert.ToUInt64(line["SigIgn:".Length..].Trim(), 16) >> (signal - 1) & 1) != 0;
        }
    }

    [UnixFact]
    public async Task WhatTheCallerHeldOpen_IsNotKeptOpenByTheRun()
    {
        using FakeLaunch fake = new();
        // A descriptor that children inherit, as a caller's harness may leave one.
        using AnonymousPipeServerStream pipe = new(PipeDirection.In, HandleInheritability.Inheritable);
        string held = File.ResolveLinkTarget($"/proc/self/fd/{pipe.GetClientHandleAsString()}", false)!.Name;

        EngineStart start = await fake.StartAsync();

        await using EngineRun run = start.Run!;
        await using DevBridgeClient client = start.Client!;
        foreach (ProcessIdentity? process in (ProcessIdentity?[])[run.Keeper, run.Engine, run.Display])
        {
            foreach (string descriptor in Directory.GetFiles($"/proc/{process!.Value.Pid}/fd"))
            {
                File.ResolveLinkTarget(descriptor, false)?.Name.Should().NotBe(held);
            }
        }

        pipe.DisposeLocalCopyOfClientHandle();
    }

    [UnixFact]
    public async Task AReleasedEngine_OutlivesItsStarter_AndIsStoppedByAnother()
    {
        using FakeLaunch fake = new();
        EngineStart start = await fake.StartAsync();
        await start.Client!.DisposeAsync();
        EngineRun run = start.Run!;
        ProcessIdentity keeper = run.Keeper;
        ProcessIdentity? engine = run.Engine, display = run.Display;
        run.Release();
        await run.DisposeAsync();

        // Given time to notice the closed pipe, the keeper must not take it as a death.
        await Task.Delay(500);
        FakeLaunch.Alive(engine, display, keeper).Should().HaveCount(3);

        EngineRun later = EngineRun.Open(fake.RunDirectory, keeper);
        BridgeResult<DevBridgeClient> client = await DevBridgeClient.ConnectAsync(later.SocketPath, observer: later);
        RunClosing report = await StopAsync(later, client.Value!, QuitTimeout);
        await client.Value!.DisposeAsync();

        report.Failures.Should().BeEmpty();
        report.ExitCode.Should().Be(0);
        (await FakeLaunch.GoneAsync(engine, display, keeper)).Should().BeTrue();
    }

    [UnixFact]
    public async Task AKeeperThatWasKilled_LeavesTheRestToTheToolToEnd()
    {
        using FakeLaunch fake = new();
        EngineStart start = await fake.StartAsync();
        await start.Client!.DisposeAsync();
        EngineRun run = start.Run!;
        ProcessIdentity? engine = run.Engine, display = run.Display;
        run.Release();

        run.Keeper.Kill();
        (await FakeLaunch.GoneAsync(run.Keeper)).Should().BeTrue();
        run.Kill();

        (await FakeLaunch.GoneAsync(engine, display)).Should().BeTrue();
    }

    [UnixFact]
    public async Task AnEngineThatEndsBeforeTheBridge_IsAFailedStartWithItsReason()
    {
        using FakeLaunch fake = new();
        fake.Exit(134);

        EngineStart start = await EngineProcess.StartAsync(fake.Options());

        start.Started.Should().BeFalse();
        start.Failure!.Code.Should().Be(FailureCodes.StartFailed);
        start.Failure.Why.Should().Contain("134").And.Contain("boom");
        (await FakeLaunch.GoneAsync(start.Run!.Display, start.Run.Engine, start.Run.Keeper)).Should().BeTrue();
    }

    [UnixFact]
    public async Task ADisplayThatDoesNotStart_IsAFailedStart()
    {
        using FakeLaunch fake = new();

        EngineStart start = await EngineProcess.StartAsync(
            fake.Options() with { DisplayCommand = ["bash", "-c", "echo no screen >&2; exit 1", "--"] });

        start.Failure!.What.Should().Contain("display");
        start.Failure.Why.Should().Contain("no screen");
    }

    [UnixTheory]
    [InlineData("no-such-setsid", "bash", "no-such-setsid could not be run, so nothing was started", "no-such-setsid")]
    [InlineData("setsid", "no-such-bash", "the engine could not be started", "is no-such-bash installed?")]
    public async Task AProgramOfTheKeeperThatIsMissing_IsNamed(string session, string shell, string what, string why)
    {
        using FakeLaunch fake = new();

        EngineStart start = await EngineProcess.StartAsync(fake.Options() with { KeeperCommand = [session, shell] });

        start.Started.Should().BeFalse();
        start.Failure!.Code.Should().Be(FailureCodes.StartFailed);
        start.Failure.What.Should().Be(what);
        start.Failure.Why.Should().Contain(why);
    }

    [UnixFact]
    public async Task AnOwnedRunWhoseKeeperWasKilled_EndsWithItsOwner()
    {
        using FakeLaunch fake = new();
        EngineStart start = await fake.StartAsync();
        await start.Client!.DisposeAsync();
        EngineRun run = start.Run!;
        ProcessIdentity? engine = run.Engine, display = run.Display;
        run.Keeper.Kill();
        (await FakeLaunch.GoneAsync(run.Keeper)).Should().BeTrue();

        await run.DisposeAsync();

        (await FakeLaunch.GoneAsync(engine, display)).Should().BeTrue();
    }

    [UnixFact]
    public async Task AnEngineThatNeverOpensTheBridge_IsEndedAfterTheTimeout()
    {
        using FakeLaunch fake = new();

        EngineStart start = await EngineProcess.StartAsync(
            fake.Options() with { StartTimeout = TimeSpan.FromSeconds(30) });

        start.Failure!.Code.Should().Be(FailureCodes.StartFailed);
        start.Failure.Why.Should().Contain("-p:DevBridge=true");
        (await FakeLaunch.GoneAsync(start.Run!.Display, start.Run.Engine, start.Run.Keeper)).Should().BeTrue();
    }

    [UnixFact]
    public async Task AnEngineThatHangsAfterItsRefusal_IsNamedByIt_AndNoAnnouncedRefusalExcusesIt()
    {
        using FakeLaunch fake = new();

        EngineStart start = await EngineProcess.StartAsync(fake.Options() with
        {
            EngineCommand = ["bash", "-c", "echo '[CANNOT START] a file is missing; unpack it' >&2; exec sleep 600", "--"],
            StartTimeout = TimeSpan.FromSeconds(10),
        });

        start.Failure!.What.Should().Be(
            "the engine said that it cannot start and did not end: a file is missing; unpack it");
        start.Failure.Why.Should().NotContain("DevBridge=true");
        new FailureExpectation(FailureCodes.StartFailed, "file is missing").Matches(start.Failure).Should().BeFalse();
        (await FakeLaunch.GoneAsync(start.Run!.Display, start.Run.Engine, start.Run.Keeper)).Should().BeTrue();
    }

    [UnixFact]
    public async Task ADisplayThatNeverGetsReady_IsEndedWithEverythingElse()
    {
        using FakeLaunch fake = new();

        EngineStart start = await EngineProcess.StartAsync(fake.Options() with
        {
            DisplayCommand = ["bash", "-c", "exec sleep 600", "--"],
            StartTimeout = TimeSpan.FromSeconds(10),
        });

        start.Failure!.What.Should().Contain("display did not become ready");
        (await FakeLaunch.GoneAsync(start.Run!.Display, start.Run.Keeper)).Should().BeTrue();
    }

    [Fact]
    public void AProcessIsNamedByItsNumberAndItsStartTime()
    {
        ProcessIdentity own = ProcessIdentity.Of(Environment.ProcessId)!.Value;
        ProcessIdentity stale = own with { StartTime = own.StartTime + 1 };

        own.IsAlive.Should().BeTrue();
        stale.IsAlive.Should().BeFalse();
        stale.Kill();
        own.IsAlive.Should().BeTrue("a number of another process is never signalled");
    }

    [Theory]
    [InlineData("{\"targets\":{\".NETCoreApp,Version=v10.0\":{\"DualFrontier.DevBridge/1.0.0\":{}}}}", false, true)]
    [InlineData("{\"targets\":{\".NETCoreApp,Version=v10.0\":{\"DualFrontier.Application/1.0.0\":{}}}}", true, false)]
    [InlineData(null, true, true)]
    [InlineData(null, false, false)]
    public void ALauncherWithTheBridge_IsKnownByItsDependencyList(string? deps, bool leftoverDll, bool expected)
    {
        using TempDirectory directory = new();
        File.WriteAllText(directory.File(LauncherLocator.LauncherDll), "");
        if (deps is not null)
        {
            File.WriteAllText(directory.File("DualFrontier.Launcher.deps.json"), deps);
        }

        if (leftoverDll)
        {
            File.WriteAllText(directory.File("DualFrontier.DevBridge.dll"), "");
        }

        LauncherLocator.HasBridge(directory.File(LauncherLocator.LauncherDll)).Should().Be(expected);
    }

    [Fact]
    public async Task ALauncherWithoutTheBridge_IsAnsweredWithTheBuildCommands_AndNothingStarts()
    {
        using TempDirectory directory = new();
        File.WriteAllText(directory.File(LauncherLocator.LauncherDll), "");

        EngineStart start = await EngineProcess.StartAsync(new EngineProcessOptions
        {
            RunDirectory = directory.File("run"), Launcher = directory.File(LauncherLocator.LauncherDll),
        });

        start.Refusal.Should().Contain("without the development bridge").And.Contain("-p:DevBridge=true")
            .And.Contain("-DDF_DEVBRIDGE=ON");
        start.Run.Should().BeNull();
        Directory.Exists(directory.File("run")).Should().BeFalse();
    }

    [Fact]
    public void TheLauncher_IsFoundAsADirectoryOrAsItsDll_ElseByWalkingUp()
    {
        using TempDirectory directory = new();
        string release = directory.File("src/DualFrontier.Launcher/bin/Release/net10.0");
        Directory.CreateDirectory(release);
        Directory.CreateDirectory(directory.File("deep/er"));
        string dll = Path.Combine(release, LauncherLocator.LauncherDll);
        File.WriteAllText(dll, "");

        LauncherLocator.Find(release, directory.Path).Should().Be(dll);
        LauncherLocator.Find(dll, directory.Path).Should().Be(dll);
        LauncherLocator.Find(directory.File("nowhere"), directory.Path).Should().BeNull();
        if (Environment.GetEnvironmentVariable(LauncherLocator.Variable) is null)
        {
            LauncherLocator.Find(null, directory.File("deep/er")).Should().Be(dll);
        }
    }
}
