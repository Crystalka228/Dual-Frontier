using DualFrontier.Runtime.Input;

namespace DualFrontier.Launcher;

/// <summary>
/// Something that can open over the game and has the keyboard and the mouse while it is open. It is called on
/// the main thread, between two frames.
/// </summary>
internal interface IInputScreen
{
    /// <summary>Whether it is open now.</summary>
    bool IsOpen { get; }

    /// <summary>
    /// One event, in the order they happened. An open screen gets every one, those of the window included. A
    /// closed one gets the presses of keys alone, without repeats, to find the one that opens it.
    /// </summary>
    void Take(IInputEvent input);
}
