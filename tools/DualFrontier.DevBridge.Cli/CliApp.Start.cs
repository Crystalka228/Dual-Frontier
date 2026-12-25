using System;
using System.IO;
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
        _args.Allow(0, 0, "paused", "menu", "gpu", "launcher", "build", "expect-failure", "start-timeout");
        FailureExpectation? expected = FailureExpectation.Parse(_args.Value("expect-failure"));
        int? startTimeout = _args.Int("start-timeout", Limits.Seconds);
        string? build = LauncherLocator.Configuration(_args.Value("build"));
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

        string? launcher = LauncherLocator.Find(_args.Value("launcher"), _context.CurrentDirectory, build);
        if (launcher is null && build is not null)
        {
            return Outcome.Wrong(LauncherLocator.NotBuilt(build));
        }

        if (launcher is null && _args.Value("launcher") is string missing)
        {
            return Outcome.Wrong(LauncherLocator.Missing(missing));
        }

        EngineProcessOptions options = new()
        {
            RunDirectory = store.NewRun(),
            Launcher = launcher,
            Paused = _args.Has("paused"),
            StartInMenu = _args.Has("menu"),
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
            RunFailure? failure = null;
            if (options.StartInMenu)
            {
                failure = tracked.CheckStartedInTheMenu(await client.StatusAsync().ConfigureAwait(false));
            }
            else if (options.Paused)
            {
                BridgeResult<SimState> read = await client.SimStateAsync().ConfigureAwait(false);
                failure = tracked.CheckStartedPaused(read);
                sim = read.Value;
            }

            if (failure is not null)
            {
                await run.DisposeAsync().ConfigureAwait(false);
                return NeverStarted(tracked, failure);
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
            return new Outcome
            {
                Verdict = options.StartInMenu ? tracked.StartedInTheMenu(options.Paused) : tracked.Started(sim),
                Text = ReplyText.Of(engine, run, options.UseGpu) + (launcher is null ? "" : $"\nlauncher: {launcher}"),
                Result = new JsonObject
                {
                    ["pid"] = engine.ProcessId,
                    ["contract"] = engine.Contract,
                    ["display"] = run.DisplayNumber,
                    ["nativeProvider"] = engine.HasNativeProvider,
                    ["run"] = run.Directory,
                    ["launcher"] = launcher,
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
