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
    // After the client has left nobody waits for an answer: the engine gets a short time for each call, and a
    // limit over all of them.
    private static readonly TimeSpan LastQuit = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan LastStop = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan LastCall = TimeSpan.FromSeconds(10);
    private static readonly DevBridgeClientOptions LastCalls = new()
    {
        ConnectTimeout = LastCall, ReplyTimeout = LastCall, PendingDeadline = LastCall, BusyDeadline = LastCall,
        LossSettle = LastCall,
    };

    private readonly ServerSettings _settings;
    private readonly RunStore _store;
    private readonly References _references;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly FileNotes _notes = new();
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
            CallToolResult answer = await AnswerAsync(tool, arguments, parameters, cancellation).ConfigureAwait(false);
            return ToolAnswer.With(answer, _notes.Take());
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<CallToolResult> AnswerAsync(
        string tool, IDictionary<string, JsonElement>? arguments, IReadOnlyCollection<string> parameters,
        CancellationToken cancellation)
    {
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
            // A file of the references, or the state directory before anything was started or asked. A file of
            // a run never comes here: it is a note below the verdict.
            return ToolAnswer.Wrong(ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Console.Error.WriteLine(ex);
            return _running is Running running
                ? ToolAnswer.Of(running.Tracked.ToolFailed(ex, tool), "game_stop closes the run")
                : ToolAnswer.OfTheTool(ex);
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

            RunClosing closing;
            using CancellationTokenSource limit = new(LastStop);
            try
            {
                closing = await CloseRunAsync(
                        new StopOptions { QuitTimeout = LastQuit, Client = LastCalls, Force = true }, limit.Token)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"df-devbridge: ending the engine by force: {ex.Message}");
                closing = await _running.Tracked
                    .ForceAsync(
                        "ending the server",
                        $"it did not end within {LastStop.TotalSeconds:0} seconds after the client left")
                    .ConfigureAwait(false);
                _running = null;
            }

            Console.Error.WriteLine($"df-devbridge: the client left; {closing.Verdict.Line}");
            foreach (string note in _notes.Take())
            {
                Console.Error.WriteLine($"df-devbridge: not written: {note}");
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
        TrackedRun tracked = TrackedRun.Begin(run, start.Client, expected, notes: _notes);
        if (start.Failure is not null)
        {
            return ToolAnswer.Of(tracked.NeverStarted(start.Failure), $"run: {run.Directory}", full: true);
        }

        _running = new Running(Path.GetFileName(run.Directory), tracked) { Client = start.Client };

        SimState? sim = null;
        if (paused)
        {
            BridgeResult<SimState> read = await start.Client!.SimStateAsync(cancellation).ConfigureAwait(false);
            if (tracked.CheckStartedPaused(read) is RunFailure failure)
            {
                // The session stays: log_tail and game_stop work on it.
                return ToolAnswer.Of(tracked.Judge(failure), $"session: {_running.Id}\ngame_stop closes the run");
            }

            sim = read.Value;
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
        RunClosing closing = await CloseRunAsync(
                new StopOptions { QuitTimeout = _settings.QuitTimeout, Client = _settings.Client, Force = true }, cancellation)
            .ConfigureAwait(false);

        StringBuilder text = new();
        text.Append($"exit code: {closing.ExitCode?.ToString() ?? "not seen"}\n");
        text.Append($"ended: {closing.Ending}\n");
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

    private async Task<RunClosing> CloseRunAsync(StopOptions options, CancellationToken cancellation)
    {
        Running running = _running!;
        RunClosing? closing = await running.Tracked
            .StopAsync(running.IsBroken ? null : running.Client, options, cancellation)
            .ConfigureAwait(false);
        await running.DisposeClientAsync().ConfigureAwait(false);
        _running = null;
        return closing ?? throw new InvalidOperationException("A forced stop was refused.");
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

    /// <summary>The connection of the session, or a new one after a call has said that it broke.</summary>
    private async Task<BridgeResult<DevBridgeClient>> ConnectedAsync(Running running, CancellationToken cancellation)
    {
        if (running.Client is DevBridgeClient client && !running.IsBroken)
        {
            return BridgeResult<DevBridgeClient>.Ok(client);
        }

        await running.DisposeClientAsync().ConfigureAwait(false);
        BridgeResult<DevBridgeClient> connected =
            await running.Tracked.AttachAsync(_settings.Client, cancellation).ConfigureAwait(false);
        running.Client = connected.Value;
        return connected;
    }

    private static CallToolResult Problem<T>(Running running, BridgeResult<T> answer, string during)
    {
        CallProblem problem = running.Tracked.Explain(answer, during);
        running.NoteEnd();
        return Problem(problem);
    }

    private static CallToolResult Problem(CallProblem problem)
        => problem.Verdict is null
            ? throw new UsageException(problem.Refusal!)
            : ToolAnswer.Of(problem.Verdict, "game_stop closes the run");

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

    /// <summary>The run that goes on; <see cref="Client"/> is null when attaching again has failed.</summary>
    private sealed class Running(string id, TrackedRun tracked)
    {
        public string Id { get; } = id;

        public TrackedRun Tracked { get; } = tracked;

        public DevBridgeClient? Client { get; set; }

        /// <summary>A call has told of the end of the connection. Until one has, the next call must find it.</summary>
        public bool IsBroken { get; private set; }

        /// <summary>After a call that told what went wrong.</summary>
        public void NoteEnd() => IsBroken = Client is { ConnectionEnded: true };

        public async Task DisposeClientAsync()
        {
            IsBroken = false;
            if (Client is DevBridgeClient client)
            {
                Client = null;
                await client.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
