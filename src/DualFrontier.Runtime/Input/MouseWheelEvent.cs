namespace DualFrontier.Runtime.Input;

/// <summary>The wheel turned.</summary>
/// <param name="Delta">Whole notches, positive away from the player (up). Never 0.</param>
/// <param name="X">Where the pointer was, as in <see cref="MouseMovedEvent"/>.</param>
/// <param name="Y">Where the pointer was, as in <see cref="MouseMovedEvent"/>.</param>
public sealed record MouseWheelEvent(int Delta, int X, int Y) : IInputEvent;
