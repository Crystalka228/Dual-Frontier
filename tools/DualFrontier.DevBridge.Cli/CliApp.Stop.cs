using System;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using DualFrontier.DevBridge.Client;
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
        TrackedRun tracked = Kept();
        RunClosing? closing = await tracked
            .StopAsync(
                null,
                new StopOptions
                {
                    QuitTimeout = TimeSpan.FromSeconds(quitSeconds), Client = clientOptions, Force = _args.Has("force"),
                })
            .ConfigureAwait(false);
        if (closing is null)
        {
            return Outcome.Wrong(
                tracked.ClosedByAnother ?? "another command holds the bridge; wait for it, or `stop --force`");
        }

        JsonArray others = new();
        StringBuilder text = new($"run: {tracked.Run.Directory}\nthe engine ended: {closing.Ending}\n");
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
                ["run"] = tracked.Run.Directory, ["exitCode"] = closing.ExitCode, ["ending"] = closing.Ending,
                ["tick"] = closing.Tick, ["failures"] = others,
            },
        };
    }
}
