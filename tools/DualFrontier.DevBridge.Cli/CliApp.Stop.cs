using System;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.DevBridge.Client;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Runs;
using DualFrontier.DevBridge.Client.Verdicts;

namespace DualFrontier.DevBridge.Cli;

internal sealed partial class CliApp
{
    private async Task<Outcome> StopAsync()
    {
        _args.Allow(0, 0, "force", "quit-timeout");
        int quitSeconds = _args.Int("quit-timeout", 1) ?? 60;
        DevBridgeClientOptions clientOptions = ClientOptions();
        RunStore store = Store();
        TrackedRun tracked = TrackedRun.Open(store.Load() ?? throw NoEngine(), store);
        EngineRun run = tracked.Run;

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
            else
            {
                tracked.Note(connected, "attaching for the stop");
            }
        }

        RunClosing closing = await tracked.StopAsync(client, TimeSpan.FromSeconds(quitSeconds)).ConfigureAwait(false);
        if (client is not null)
        {
            await client.DisposeAsync().ConfigureAwait(false);
        }

        JsonArray others = new();
        StringBuilder text = new($"run: {run.Directory}\n");
        foreach (RunFailure failure in closing.Failures)
        {
            others.Add($"{failure.Code}: {failure.What} ({failure.Where}): {failure.Why}");
        }

        if (closing.Failures.Count > 1)
        {
            text.Append("everything that went wrong:\n");
            foreach (JsonNode? line in others)
            {
                text.Append($"  {line}\n");
            }
        }

        return new Outcome
        {
            Verdict = closing.Verdict,
            Full = true,
            Text = text.ToString(),
            Result = new JsonObject
            {
                ["run"] = run.Directory, ["exitCode"] = closing.ExitCode, ["tick"] = closing.Tick, ["failures"] = others,
            },
        };
    }
}
