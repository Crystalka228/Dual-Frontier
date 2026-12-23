namespace DualFrontier.Runtime.Input;

/// <summary>A button of the mouse went down or up.</summary>
/// <param name="Button">Which one.</param>
/// <param name="Pressed">True for down.</param>
/// <param name="X">Where the pointer was, as in <see cref="MouseMovedEvent"/>.</param>
/// <param name="Y">Where the pointer was, as in <see cref="MouseMovedEvent"/>.</param>
public sealed record MouseButtonEvent(MouseButton Button, bool Pressed, int X, int Y) : IInputEvent;
