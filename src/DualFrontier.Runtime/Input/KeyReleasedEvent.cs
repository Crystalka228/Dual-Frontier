namespace DualFrontier.Runtime.Input;

/// <summary>
/// A key went up. The release of a key that is still held when the window loses the focus never comes: who
/// remembers held keys forgets them at a <see cref="WindowFocusEvent"/>.
/// </summary>
public sealed record KeyReleasedEvent(Key Key) : IInputEvent;
