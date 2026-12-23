using System;
using System.Threading.Tasks;
using DualFrontier.DevBridge.Client;
using DualFrontier.DevBridge.Client.Engine;

namespace DualFrontier.DevBridge.Cli;

/// <summary>One command's hold on the run: the state, the engine and, when it lives, the client.</summary>
internal sealed record Attachment(SessionState State, EngineRun Run) : IAsyncDisposable
{
    public DevBridgeClient? Client { get; init; }

    public async ValueTask DisposeAsync()
    {
        if (Client is not null)
        {
            await Client.DisposeAsync().ConfigureAwait(false);
        }
    }
}
