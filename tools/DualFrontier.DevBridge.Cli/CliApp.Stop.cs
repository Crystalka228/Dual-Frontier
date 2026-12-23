using System;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using DualFrontier.DevBridge.Client;
using DualFrontier.DevBridge.Client.Replies;
using DualFrontier.DevBridge.Client.Runs;
using DualFrontier.DevBridge.Client.Verdicts;

namespace DualFrontier.DevBridge.Cli;

internal sealed partial class CliApp
{
    private async Task<Outcome> StopAsync()
    {
        _args.Allow(0, 0, "force", "quit-timeout");
        int? quitSeconds = _args.Int("quit-timeout", Limits.Seconds);
        DevBridgeClientOptions clientOptions = ClientOptions();
        TrackedRun tracked = Kept();
        RunClosing? closing = await tracked
            .StopAsync(
                null,
                new StopOptions
                {
                    QuitTimeout = quitSeconds is int seconds ? TimeSpan.FromSeconds(seconds) : Limits.DefaultQuitTimeout,
                    Client = clientOptions, Force = _args.Has("force"),
                })
            .ConfigureAwait(false);
        if (closing is null)
        {
            return Outcome.Wrong(
                tracked.ClosedByAnother ?? "another command holds the bridge; wait for it, or `stop --force`");
        }

        JsonArray others = new();
        foreach (RunFailure failure in closing.Failures)
        {
            others.Add(failure.Sentence);
        }

        return new Outcome
        {
            Verdict = closing.Verdict,
            Full = true,
            Text = ReplyText.Of(closing, tracked.Run),
            Result = new JsonObject
            {
                ["run"] = tracked.Run.Directory, ["exitCode"] = closing.ExitCode, ["ending"] = closing.Ending,
                ["tick"] = closing.Tick, ["failures"] = others,
            },
        };
    }
}
