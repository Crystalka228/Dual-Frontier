using System;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.DevBridge.Client;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Verdicts;

namespace DualFrontier.DevBridge.Cli;

internal sealed partial class CliApp
{
    private async Task<Outcome> StopAsync()
    {
        _args.Allow(0, 0, "force", "quit-timeout");
        int quitSeconds = _args.Int("quit-timeout", 1) ?? 60;
        DevBridgeClientOptions clientOptions = ClientOptions();
        StateStore store = Store();
        SessionState state = store.Load() ?? throw NoEngine();
        EngineRun run = EngineRun.Open(state.RunDirectory, new ProcessIdentity(state.KeeperPid, state.KeeperStart));

        DevBridgeClient? client = null;
        if (run.EngineAlive)
        {
            BridgeResult<DevBridgeClient> connected =
                await DevBridgeClient.ConnectAsync(run.SocketPath, clientOptions, run).ConfigureAwait(false);
            if (connected.IsOk)
            {
                client = connected.Value;
            }
            else if (connected.Status == DevBridgeStatus.CondBusy && !_args.Has("force"))
            {
                return Outcome.Wrong("another command holds the bridge; wait for it, or `stop --force`");
            }
            else if (RunFailures.Of(connected, "attaching for the stop") is RunFailure failure)
            {
                state.Add(failure);
            }
        }

        StopReport report = await run.StopAsync(client, TimeSpan.FromSeconds(quitSeconds)).ConfigureAwait(false);
        if (client is not null)
        {
            await client.DisposeAsync().ConfigureAwait(false);
        }

        if (report.LastFrame is not null)
        {
            KeepAsLast(new Attachment(state, run), report.LastFrame);
        }

        foreach (RunFailure failure in report.Failures)
        {
            // The same death seen by an earlier command is told once.
            if (!state.Failures.Exists(f => f.Code == failure.Code))
            {
                state.Add(failure);
            }
        }

        long? tick = report.Status?.Tick ?? state.Tick;
        RunVerdict verdict = RunVerdict.Judge(
            state.Failures, Expectation(state.Expect), runEnded: true, "the engine stopped when asked",
            tick is null ? "the whole run" : $"the whole run, {tick} ticks", state.LastFrame, run.LogTail(40));
        File.WriteAllText(Path.Combine(run.Directory, "verdict.txt"), verdict.Describe());
        store.Clear();

        JsonArray others = new();
        StringBuilder text = new($"run: {run.Directory}\n");
        foreach (RunFailure failure in state.Failures)
        {
            others.Add($"{failure.Code}: {failure.What} ({failure.Where}): {failure.Why}");
        }

        if (state.Failures.Count > 1)
        {
            text.Append("everything that went wrong:\n");
            foreach (JsonNode? line in others)
            {
                text.Append($"  {line}\n");
            }
        }

        return new Outcome
        {
            Verdict = verdict,
            Full = true,
            Text = text.ToString(),
            Result = new JsonObject
            {
                ["run"] = run.Directory, ["exitCode"] = report.ExitCode, ["tick"] = tick, ["failures"] = others,
            },
        };
    }
}
