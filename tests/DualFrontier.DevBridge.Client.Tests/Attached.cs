using System;
using System.Threading.Tasks;
using AwesomeAssertions;
using DualFrontier.DevBridge.Client.Tests.Fakes;

namespace DualFrontier.DevBridge.Client.Tests;

/// <summary>A fake engine with a client attached.</summary>
internal sealed class Attached : IAsyncDisposable
{
    private readonly TempDirectory _directory = new();

    private Attached()
    {
        Engine = new FakeEngine(_directory.File("s"));
    }

    public FakeEngine Engine { get; }

    public StubObserver Observer { get; } = new();

    public DevBridgeClient Client { get; private set; } = null!;

    public static async Task<Attached> ConnectAsync(DevBridgeClientOptions? options = null)
    {
        Attached attached = new();
        BridgeResult<DevBridgeClient> connected = await DevBridgeClient.ConnectAsync(
            attached.Engine.SocketPath, options, attached.Observer);
        connected.IsOk.Should().BeTrue(connected.Message);
        attached.Client = connected.Value!;
        return attached;
    }

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        Engine.Dispose();
        _directory.Dispose();
    }
}
