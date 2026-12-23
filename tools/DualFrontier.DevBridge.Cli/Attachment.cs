using System;
using System.Threading.Tasks;
using DualFrontier.DevBridge.Client;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Runs;

namespace DualFrontier.DevBridge.Cli;

/// <summary>One command's hold on the run: the run and, when the engine lives, the client.</summary>
internal sealed record Attachment(TrackedRun Tracked) : IAsyncDisposable
{
    public KeptRun State => Tracked.State;

    public EngineRun Run => Tracked.Run;

    public DevBridgeClient? Client { get; init; }

    public async ValueTask DisposeAsync()
    {
        if (Client is not null)
        {
            await Client.DisposeAsync().ConfigureAwait(false);
        }
    }
}
