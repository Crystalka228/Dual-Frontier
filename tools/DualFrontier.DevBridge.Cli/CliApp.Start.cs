using System;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using DualFrontier.DevBridge.Client;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Replies;
using DualFrontier.DevBridge.Client.Runs;
using DualFrontier.DevBridge.Client.Verdicts;

namespace DualFrontier.DevBridge.Cli;

internal sealed partial class CliApp
{
    private async Task<Outcome> StartAsync()
    {
        _args.Allow(0, 0, "paused", "gpu", "launcher", "expect-failure", "start-timeout");
        FailureExpectation? expected = FailureExpectation.Parse(_args.Value("expect-failure"));
        int? startTimeout = _args.Int("start-timeout", 1);
        DevBridgeClientOptions clientOptions = ClientOptions();
        RunStore store = Store();

        // Two starts at once would both find no run, and the engine of the first would be forgotten.
        using FileStream gate = store.LockStarts();
        if (store.Load() is KeptRun old)
        {
            return Outcome.Wrong(TrackedRun.Open(old).Run.EngineAlive
                ? $"an engine is already running (run {old.RunDirectory}); `stop` it first"
                : $"the last run was never closed (run {old.RunDirectory}); `stop` gives its verdict");
        }

        string? launcher = LauncherLocator.Find(_args.Value("launcher"), _context.CurrentDirectory);
        if (launcher is null && _args.Value("launcher") is string missing)
        {
            return Outcome.Wrong($"there is no Launcher at {missing}; build it:\n{LauncherLocator.BuildCommands}");
        }

        EngineProcessOptions options = new()
        {
            RunDirectory = store.NewRun(),
            Launcher = launcher,
            Paused = _args.Has("paused"),
            UseGpu = _args.Has("gpu"),
            Client = clientOptions,
        };
        if (startTimeout is int seconds)
        {
            options = options with { StartTimeout = TimeSpan.FromSeconds(seconds) };
        }

        EngineStart start = await EngineProcess.StartAsync(_context.Prepare(options)).ConfigureAwait(false);
        if (start.Refusal is not null)
        {
            TryRemove(options.RunDirectory);
            return Outcome.Wrong(start.Refusal);
        }

        EngineRun run = start.Run!;
        if (start.Failure is not null)
        {
            return NeverStarted(TrackedRun.Begin(run, null, expected, store, _notes), start.Failure);
        }

        await using (run)
        await using (DevBridgeClient client = start.Client!)
        {
            TrackedRun tracked = TrackedRun.Begin(run, client, expected, store, _notes);
            SimState? sim = null;
            if (options.Paused)
            {
                BridgeResult<SimState> read = await client.SimStateAsync().ConfigureAwait(false);
                if (tracked.CheckStartedPaused(read) is RunFailure failure)
                {
                    await run.DisposeAsync().ConfigureAwait(false);
                    return NeverStarted(tracked, failure);
                }

                sim = read.Value;
            }

            // Saved before the release: a crash in between leaves a state without processes, never the
            // reverse.
            if (!tracked.Save())
            {
                return Outcome.Wrong("the run cannot be kept for the next command, so the engine was ended");
            }

            _tracked = tracked;
            run.Release();

            EngineHello engine = client.Engine;
            string driver = options.UseGpu ? "the real card" : "the software driver";
            string paused = sim is null ? "" : $", paused at tick {sim.Tick}";
            StringBuilder text = new();
            text.Append($"engine: pid {engine.ProcessId}, contract {engine.Contract}, ")
                .Append($"native provider {(engine.HasNativeProvider ? "present" : "absent")}\n");
            text.Append($"display: :{run.DisplayNumber}, {driver}\n");
            text.Append($"run: {run.Directory}\n");
            return new Outcome
            {
                Verdict = tracked.AsIntended($"the engine runs on a virtual display{paused}", "after the start"),
                Text = text.ToString(),
                Result = new JsonObject
                {
                    ["pid"] = engine.ProcessId,
                    ["contract"] = engine.Contract,
                    ["display"] = run.DisplayNumber,
                    ["nativeProvider"] = engine.HasNativeProvider,
                    ["run"] = run.Directory,
                    ["tick"] = sim?.Tick,
                },
            };
        }
    }
    // The processes have ended before this is asked.
    private static Outcome NeverStarted(TrackedRun tracked, RunFailure failure) => new()
    {
        Verdict = tracked.NeverStarted(failure), Full = true, Text = $"run: {tracked.Run.Directory}",
        Result = new JsonObject { ["run"] = tracked.Run.Directory },
    };
}
