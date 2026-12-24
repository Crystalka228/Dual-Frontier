namespace DualFrontier.Runtime.Input;

/// <summary>
/// The pointer moved. The position is in pixels of the inside of the window, from its upper left corner. With a
/// button held it can lie outside.
/// </summary>
public sealed record MouseMovedEvent(int X, int Y) : IInputEvent;
