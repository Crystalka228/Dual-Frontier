namespace DualFrontier.Runtime.Input;

/// <summary>
/// Names a key of X11 by the name its place has in the keymap, such as <c>AC01</c> for the first key of the
/// row in the middle. A keysym would not do, because it is what the layout writes there. A key code would
/// not do either: its numbers are those of the X server and not of the protocol.
/// </summary>
public static class XkbKeyNameMapper
{
    public static Key Map(string name) => name switch
    {
        "ESC" => Key.Escape,
        "FK01" => Key.F1,
        "FK02" => Key.F2,
        "FK03" => Key.F3,
        "FK04" => Key.F4,
        "FK05" => Key.F5,
        "FK06" => Key.F6,
        "FK07" => Key.F7,
        "FK08" => Key.F8,
        "FK09" => Key.F9,
        "FK10" => Key.F10,
        "FK11" => Key.F11,
        "FK12" => Key.F12,

        "AE01" => Key.Digit1,
        "AE02" => Key.Digit2,
        "AE03" => Key.Digit3,
        "AE04" => Key.Digit4,
        "AE05" => Key.Digit5,
        "AE06" => Key.Digit6,
        "AE07" => Key.Digit7,
        "AE08" => Key.Digit8,
        "AE09" => Key.Digit9,
        "AE10" => Key.Digit0,
        "BKSP" => Key.Backspace,

        "TAB" => Key.Tab,
        "AD01" => Key.Q,
        "AD02" => Key.W,
        "AD03" => Key.E,
        "AD04" => Key.R,
        "AD05" => Key.T,
        "AD06" => Key.Y,
        "AD07" => Key.U,
        "AD08" => Key.I,
        "AD09" => Key.O,
        "AD10" => Key.P,

        "AC01" => Key.A,
        "AC02" => Key.S,
        "AC03" => Key.D,
        "AC04" => Key.F,
        "AC05" => Key.G,
        "AC06" => Key.H,
        "AC07" => Key.J,
        "AC08" => Key.K,
        "AC09" => Key.L,
        "RTRN" or "KPEN" => Key.Enter,

        "AB01" => Key.Z,
        "AB02" => Key.X,
        "AB03" => Key.C,
        "AB04" => Key.V,
        "AB05" => Key.B,
        "AB06" => Key.N,
        "AB07" => Key.M,

        "LFSH" or "RTSH" => Key.Shift,
        "LCTL" or "RCTL" => Key.Control,
        "LALT" or "RALT" or "ALGR" => Key.Alt,
        "SPCE" => Key.Space,

        "LEFT" => Key.Left,
        "RGHT" => Key.Right,
        "UP" => Key.Up,
        "DOWN" => Key.Down,
        "DELE" => Key.Delete,
        "HOME" => Key.Home,
        "END" => Key.End,
        "PGUP" => Key.PageUp,
        "PGDN" => Key.PageDown,
        _ => Key.Unknown,
    };
}
