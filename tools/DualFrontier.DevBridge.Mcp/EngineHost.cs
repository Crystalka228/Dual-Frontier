using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.DevBridge.Client;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Imaging;
using DualFrontier.DevBridge.Client.Replies;
using DualFrontier.DevBridge.Client.Runs;
using DualFrontier.DevBridge.Client.Verdicts;
using DualFrontier.Runtime.Assets;
using ModelContextProtocol.Protocol;

namespace DualFrontier.DevBridge.Mcp;

/// <summary>
/// The one engine of the server, from <c>game_start</c> to <c>game_stop</c>. Calls are served one at a time.
/// The run is never released to outlive the server: when the server dies, the keeper of the run ends the
/// engine.
/// </summary>
internal sealed partial class EngineHost
{
    private static readonly TimeSpan LastQuit = TimeSpan.FromSeconds(20);

    private readonly ServerSettings _settings;
    private readonly RunStore _store;
    private readonly References _references;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Running? _running;

    public EngineHost(ServerSettings settings)
    {
        _settings = settings;
        _store = new RunStore(settings.StateDirectory);
        _references = new References(settings.ReferencesDirectory);
    }

    public async Task<CallToolResult> CallAsync(
        string tool, IDictionary<string, JsonElement>? arguments, CancellationToken cancellation)
    {
        IReadOnlyCollection<string>? parameters = ToolCatalog.ParametersOf(tool);
        if (parameters is null)
        {
            return ToolAnswer.Wrong(
                $"there is no tool `{tool}`; there are {string.Join(", ", ToolCatalog.Tools.Select(t => t.Name))}");
        }

        await _gate.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            ToolArguments args = new(arguments, parameters);
            Console.Error.WriteLine($"df-devbridge: {tool}");
            return tool switch
            {
                "game_start" => await StartAsync(args, cancellation).ConfigureAwait(false),
                "game_stop" => await StopAsync(args, cancellation).ConfigureAwait(false),
                "log_tail" => await LogAsync(args, cancellation).ConfigureAwait(false),
                _ => await WithEngineAsync(tool, args, cancellation).ConfigureAwait(false),
            };
        }
        catch (UsageException ex)
        {
            return ToolAnswer.Wrong(ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PngDecoderException)
        {
            // A file of the references or the state directory: nothing of the engine.
            return ToolAnswer.Wrong(ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Console.Error.WriteLine(ex);
            return ToolAnswer.Wrong($"the server itself failed: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Ends the engine the server started, and records the verdict of its run.</summary>
    public async Task ShutDownAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_running is null)
            {
                return;
            }

            using CancellationTokenSource limit = new(LastQuit);
            try
            {
                RunClosing closing = await CloseRunAsync(LastQuit, limit.Token).ConfigureAwait(false);
                Console.Error.WriteLine($"df-devbridge: the client left; {closing.Verdict.Line}");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"df-devbridge: ending the engine by force: {ex.Message}");
                if (_running is not null)
                {
                    await _running.Tracked
                    .ForceAsync(
                        "ending the server",
                        $"it did not end within {LastQuit.TotalSeconds:0} seconds after the client left")
                    .ConfigureAwait(false);
                _running = null;
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<CallToolResult> StartAsync(ToolArguments args, CancellationToken cancellation)
    {
        bool paused = args.Flag("paused") ?? true;
        bool gpu = args.Flag("gpu") ?? false;
        string? announced = args.Text("expect_failure");
        FailureExpectation? expected = FailureExpectation.Parse(announced);

        if (_running is Running mine)
        {
            throw new UsageException(
                $"an engine is already running or its run is not closed; game_stop session {mine.Id} first");
        }

        // Held over the whole start, so that the command line and this server do not start two at once.
        using FileStream starts = _store.LockStarts();
        if (_store.Load() is KeptRun kept)
        {
            throw new UsageException(TrackedRun.Open(kept).Run.EngineAlive
                ? $"the command line keeps an engine running (run {kept.RunDirectory}); end it with `stop` of " +
                  "DualFrontier.DevBridge.Cli first"
                : $"the command line keeps a run that was never closed (run {kept.RunDirectory}); `stop` of " +
                  "DualFrontier.DevBridge.Cli gives its verdict");
        }

        string? launcher = null;
        if (_settings.EngineScript is null)
        {
            launcher = LauncherLocator.Find(_settings.Launcher, _settings.CurrentDirectory)
                ?? (_settings.Launcher is null ? LauncherLocator.Find(null, AppContext.BaseDirectory) : null);
            if (launcher is null && _settings.Launcher is string missing)
            {
                throw new UsageException($"there is no Launcher at {missing}; build it:\n{LauncherLocator.BuildCommands}");
            }
        }

        EngineProcessOptions options = new()
        {
            RunDirectory = _store.NewRun(),
            Launcher = launcher,
            Paused = paused,
            UseGpu = gpu,
            Client = _settings.Client,
        };
        if (_settings.EngineScript is string engine)
        {
            options = options with { EngineCommand = ["bash", engine] };
        }

        if (_settings.DisplayScript is string display)
        {
            options = options with { DisplayCommand = ["bash", display] };
        }

        if (_settings.StartTimeout is TimeSpan startTimeout)
        {
            options = options with { StartTimeout = startTimeout };
        }

        EngineStart start = await EngineProcess.StartAsync(options, cancellation).ConfigureAwait(false);
        if (start.Refusal is not null)
        {
            TryRemove(options.RunDirectory);
            return ToolAnswer.Wrong(start.Refusal);
        }

        EngineRun run = start.Run!;
        if (start.Failure is not null)
        {
            RunVerdict failed = TrackedRun.NeverStarted(run, start.Failure, expected, "starting the engine");
            TrackedRun.WriteVerdict(run, failed);
            return ToolAnswer.Of(failed, $"run: {run.Directory}", full: true);
        }

        TrackedRun tracked = TrackedRun.Begin(run, expected);
        _running = new Running(Path.GetFileName(run.Directory), tracked) { Client = start.Client };

        SimState? sim = null;
        if (paused)
        {
            BridgeResult<SimState> read = await start.Client!.SimStateAsync(cancellation).ConfigureAwait(false);
            if (!read.IsOk)
            {
                // The session stays: log_tail and game_stop work on it.
                return Problem(_running, read, "reading the state after the start", $"session: {_running.Id}\n");
            }

            sim = read.Value;
            tracked.State.Tick = sim!.Tick;
        }

        EngineHello hello = start.Client!.Engine;
        string where = sim is null ? "" : $", paused at tick {sim.Tick}";
        return ToolAnswer.Of(
            tracked.AsIntended($"the engine runs on a virtual display{where}", "after the start"),
            $"session: {_running.Id}\n" +
            $"engine: pid {hello.ProcessId}, contract {hello.Contract}, " +
            $"native provider {(hello.HasNativeProvider ? "present" : "absent")}\n" +
            $"display: :{run.DisplayNumber}, {(gpu ? "the real card" : "the software driver")}\n" +
            $"run: {run.Directory}");
    }

    private async Task<CallToolResult> StopAsync(ToolArguments args, CancellationToken cancellation)
    {
        Running running = Attached(args);
        RunClosing closing = await CloseRunAsync(_settings.QuitTimeout, cancellation).ConfigureAwait(false);

        StringBuilder text = new();
        text.Append($"exit code: {closing.ExitCode?.ToString() ?? "not seen"}\n");
        text.Append($"ended: {(closing.Killed ? "killed by force" : closing.ExitCode == 0 ? "cleanly" : "not cleanly")}\n");
        text.Append($"run: {running.Tracked.Run.Directory}\n");
        if (closing.Failures.Count > 1)
        {
            text.Append("everything that went wrong:\n");
            foreach (RunFailure failure in closing.Failures)
            {
                text.Append($"  {failure.Code}: {failure.What} ({failure.Where}): {failure.Why}\n");
            }
        }

        return ToolAnswer.Of(closing.Verdict, text.ToString(), full: true);
    }

    private async Task<RunClosing> CloseRunAsync(TimeSpan quitTimeout, CancellationToken cancellation)
    {
        Running running = _running!;
        DevBridgeClient? client = running.Tracked.Run.EngineAlive
            ? (await ConnectedAsync(running, cancellation).ConfigureAwait(false)).Client
            : null;

        RunClosing closing = await running.Tracked.StopAsync(client, quitTimeout, cancellation).ConfigureAwait(false);
        if (running.Client is not null)
        {
            await running.Client.DisposeAsync().ConfigureAwait(false);
        }

        _running = null;
        return closing;
    }

    private Running Attached(ToolArguments args)
    {
        string? session = args.Text("session");
        if (_running is null)
        {
            throw new UsageException("no engine is running; start one with game_start and pass the session it returns");
        }

        if (session is null)
        {
            throw new UsageException($"`session` is needed; the current one is {_running.Id}");
        }

        return session == _running.Id
            ? _running
            : throw new UsageException($"there is no session {session}; the current one is {_running.Id}");
    }

    // A connection that broke is opened again while the engine still runs. Without a client there is the
    // failure that says why, or none when another tool holds the bridge.
    private async Task<(DevBridgeClient? Client, RunFailure? Failure)> ConnectedAsync(
        Running running, CancellationToken cancellation)
    {
        if (running.Client is not null)
        {
            return (running.Client, null);
        }

        BridgeResult<DevBridgeClient> connected = await DevBridgeClient
            .ConnectAsync(running.Tracked.Run.SocketPath, _settings.Client, running.Tracked.Run, cancellation)
            .ConfigureAwait(false);
        if (connected.IsOk)
        {
            running.Client = connected.Value;
            return (running.Client, null);
        }

        return (null, running.Tracked.Note(connected, "attaching again"));
    }

    private CallToolResult Problem<T>(Running running, BridgeResult<T> answer, string during, string text = "")
    {
        CallProblem problem = running.Tracked.Explain(answer, during);
        if (problem.Verdict is null)
        {
            throw new UsageException(problem.Refusal!);
        }

        if (answer.Outcome is BridgeOutcome.Lost or BridgeOutcome.Broken && running.Client is DevBridgeClient broken)
        {
            running.Client = null;
            _ = broken.DisposeAsync().AsTask();
        }

        return ToolAnswer.Of(problem.Verdict, text + "game_stop closes the run");
    }

    private static void TryRemove(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>The run that goes on; <see cref="Client"/> is null after its connection broke.</summary>
    private sealed class Running(string id, TrackedRun tracked)
    {
        public string Id { get; } = id;

        public TrackedRun Tracked { get; } = tracked;

        public DevBridgeClient? Client { get; set; }
    }
}
