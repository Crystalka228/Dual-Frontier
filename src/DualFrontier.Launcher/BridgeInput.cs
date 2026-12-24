using System;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.Runtime.Input;
using DualFrontier.Runtime.Window;

namespace DualFrontier.Launcher;

/// <summary>
/// The input that a tool sends over the development bridge, as the events a hand would make. They go through
/// the queue of the window, so the game cannot tell them apart. Compiled in a build with the MSBuild property
/// <c>DevBridge</c> only, and used on the main thread.
/// </summary>
internal sealed class BridgeInput
{
    private readonly InputEventQueue _queue;
    private readonly InputRouter _router;

    // Of the request in hand.
    private uint _events;

    public BridgeInput(InputEventQueue queue, InputRouter router)
    {
        _queue = queue;
        _router = router;
    }

    /// <summary>The name of the <see cref="Key"/> that is written so, in large or small letters.</summary>
    public static string? FindKey(string name)
    {
        foreach (string key in Enum.GetNames<Key>())
        {
            if (key.Equals(name, StringComparison.OrdinalIgnoreCase) && key != nameof(Key.Unknown))
                return key;
        }
        return null;
    }

    public DevBridgeInputSent SendKey(string name, DevBridgeInputKeyRequest ask)
    {
        Key key = Enum.Parse<Key>(name);
        var modifiers = (KeyModifiers)ask.Modifiers;
        for (uint i = 0; i < ask.Count; i++)
        {
            if (ask.Action != DevBridgeContract.KeyRelease)
                Send(new KeyPressedEvent(key, modifiers, Repeat: ask.Action == DevBridgeContract.KeyPress && i > 0));
            if (ask.Action != DevBridgeContract.KeyPress)
                Send(new KeyReleasedEvent(key));
        }
        return Take();
    }

    public DevBridgeInputSent SendMouse(DevBridgeInputMouseRequest ask)
    {
        Send(new MouseMovedEvent(ask.X, ask.Y));
        for (int i = 0; i < Math.Abs(ask.Count); i++)
        {
            if (ask.Action == DevBridgeContract.MouseWheel)
            {
                Send(new MouseWheelEvent(Math.Sign(ask.Count), ask.X, ask.Y));
                continue;
            }

            MouseButton button = ask.Button switch
            {
                DevBridgeContract.ButtonLeft => MouseButton.Left,
                DevBridgeContract.ButtonRight => MouseButton.Right,
                _ => MouseButton.Middle,
            };
            Send(new MouseButtonEvent(button, Pressed: true, ask.X, ask.Y));
            Send(new MouseButtonEvent(button, Pressed: false, ask.X, ask.Y));
        }
        return Take();
    }

    private void Send(IInputEvent input)
    {
        _queue.Enqueue(input);
        _events++;
    }

    // The queue was emptied before the bridge is served, so what is taken now is what was sent.
    private DevBridgeInputSent Take()
    {
        uint events = _events;
        _events = 0;
        return new DevBridgeInputSent { Events = events, Taken = (uint)_router.Route() };
    }
}
