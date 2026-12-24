namespace DualFrontier.Runtime.Input;

/// <summary>
/// A key by its place on the keyboard. A letter, a digit or a sign is named as the key that carries it on an
/// English (US) keyboard, whatever the layout in force writes there: under a Russian layout the key that
/// writes a Cyrillic letter is still <see cref="Q"/>. So this names a command and is no text.
/// <see cref="ScanCodeMapper"/> reads it from Windows and <see cref="XkbKeyNameMapper"/> from X11. The number
/// block has no names of its own but for its Enter.
/// </summary>
public enum Key
{
    /// <summary>A key without a name here. No event is published for it.</summary>
    Unknown,

    Left, Right, Up, Down,

    // The left and the right one are the same key.
    Shift, Control, Alt,

    Escape, Space, Enter, Tab, Backspace, Delete, Home, End, PageUp, PageDown,

    F1, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12,

    A, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y, Z,

    // The row above the letters.
    Digit0, Digit1, Digit2, Digit3, Digit4, Digit5, Digit6, Digit7, Digit8, Digit9,
}
