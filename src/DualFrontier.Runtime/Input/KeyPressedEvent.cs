namespace DualFrontier.Runtime.Input;

/// <summary>A key went down, or is held and the system repeats it.</summary>
/// <param name="Key">The key by its place.</param>
/// <param name="Modifiers">The modifier keys held beside it.</param>
/// <param name="Repeat">True when the key was down already.</param>
public sealed record KeyPressedEvent(
    Key Key, KeyModifiers Modifiers = KeyModifiers.None, bool Repeat = false) : IInputEvent;
