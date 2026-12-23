namespace DualFrontier.Runtime.Input;

/// <summary>
/// The window got the keyboard or lost it. A window that opens without it publishes nothing, so a loss always
/// follows a gain.
/// </summary>
public sealed record WindowFocusEvent(bool Focused) : IInputEvent;
