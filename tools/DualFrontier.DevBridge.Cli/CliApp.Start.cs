using System;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using DualFrontier.DevBridge.Client;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Replies;
using DualFrontier.DevBridge.Client.Verdicts;

namespace DualFrontier.DevBridge.Cli;

internal sealed partial class CliApp
{
    private async Task<Outcome> StartAsync()
    {
        _args.Allow(0, 0, "paused", "gpu", "launcher", "expect-failure", "start-timeout");
        FailureExpectation? expected = Expectation(_args.Value("expect-failure"));
        int? startTimeout = _args.Int("start-timeout", 1);
        DevBridgeClientOptions clientOptions = ClientOptions();
        StateStore store = Store();

        // Two starts at once would both find no run, and the engine of the first would be forgotten.
        using FileStream gate = store.LockStarts();
        if (store.Load() is SessionState old)
        {
            EngineRun oldRun = EngineRun.Open(old.RunDirectory, new ProcessIdentity(old.KeeperPid, old.KeeperStart));
            return Outcome.Wrong(oldRun.EngineAlive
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
            RunVerdict failed = RunVerdict.Judge(
                [start.Failure], expected, runEnded: true, "started", "starting the engine", null, run.LogTail(40));
            File.WriteAllText(Path.Combine(run.Directory, "verdict.txt"), failed.Describe());
            return new Outcome
            {
                Verdict = failed, Full = true, Text = $"run: {run.Directory}",
                Result = new JsonObject { ["run"] = run.Directory },
            };
        }

        await using (run)
        await using (DevBridgeClient client = start.Client!)
        {
            SessionState state = new()
            {
                RunDirectory = run.Directory,
                KeeperPid = run.Keeper.Pid,
                KeeperStart = run.Keeper.StartTime,
                Expect = expected?.ToString(),
            };
            Attachment attachment = new(state, run);
            SimState? sim = null;
            if (options.Paused)
            {
                BridgeResult<SimState> read = await client.SimStateAsync().ConfigureAwait(false);
                if (RunFailures.Of(read, "reading the state after the start") is RunFailure failure)
                {
                    // Not released: the run ends with this process.
                    RunVerdict broken = RunVerdict.Judge(
                        [failure], expected, runEnded: true, "started", failure.Where, null, run.LogTail(40));
                    return new Outcome { Verdict = broken, Full = true };
                }

                sim = read.Value;
                state.Tick = sim?.Tick;
            }

            // Saved before the release: a crash in between leaves a state without processes, never the
            // reverse.
            store.Save(state);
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
                Verdict = Judged(
                    attachment, $"the engine runs on a virtual display{paused}", "after the start"),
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
}
