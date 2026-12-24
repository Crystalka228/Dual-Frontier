using System;
using DualFrontier.Runtime.Input;
using DualFrontier.Runtime.Window;

namespace DualFrontier.Launcher;

/// <summary>
/// The one place where the input of the window goes: to the screen while it is open, and nowhere otherwise.
/// The gain and the loss of the focus are told apart from that, because they concern the game and not a
/// screen. Without events a call allocates nothing.
/// </summary>
internal sealed class InputRouter
{
    private readonly InputEventQueue _queue;
    private readonly IInputScreen? _screen;
    private readonly Action<bool>? _focusChanged;

    /// <param name="queue">What the window fills.</param>
    /// <param name="screen">What can open over the game; null when nothing can.</param>
    /// <param name="focusChanged">Told true when the window gets the focus and false when it loses it.</param>
    public InputRouter(InputEventQueue queue, IInputScreen? screen = null, Action<bool>? focusChanged = null)
    {
        _queue = queue;
        _screen = screen;
        _focusChanged = focusChanged;
    }

    /// <summary>
    /// Empties the queue. Call it once for each frame, after the window was pumped.
    /// </summary>
    /// <returns>How many events an open screen took, the one that opened or closed it included.</returns>
    public int Route()
    {
        int taken = 0;
        while (_queue.TryDequeue(out IInputEvent? input))
        {
            if (input is WindowFocusEvent focus)
                _focusChanged?.Invoke(focus.Focused);

            if (_screen is null)
                continue;
            bool wasOpen = _screen.IsOpen;
            if (!wasOpen && input is not KeyPressedEvent { Repeat: false })
                continue;
            _screen.Take(input!);
            if (wasOpen || _screen.IsOpen)
                taken++;
        }
        return taken;
    }
}
