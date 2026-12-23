using System.Collections.Concurrent;
using DualFrontier.Launcher;
using DualFrontier.Runtime.Input;
using DualFrontier.Runtime.Window;

namespace DualFrontier.DevBridge.Tests.Bridge;

/// <summary>A menu that opens and closes with F10 and keeps what reaches it, behind the router of the game.</summary>
internal sealed class FakeMenu : IInputScreen
{
    public FakeMenu()
    {
        var queue = new InputEventQueue();
        FromTheBridge = new BridgeInput(queue, new InputRouter(queue, this));
    }

    public BridgeInput FromTheBridge { get; }

    public bool IsOpen { get; private set; }

    /// <summary>What it was given, in order. The main thread adds and the test reads.</summary>
    public ConcurrentQueue<IInputEvent> Seen { get; } = new();

    public void Take(IInputEvent input)
    {
        Seen.Enqueue(input);
        if (input is KeyPressedEvent { Key: Key.F10, Repeat: false })
            IsOpen = !IsOpen;
    }
}
