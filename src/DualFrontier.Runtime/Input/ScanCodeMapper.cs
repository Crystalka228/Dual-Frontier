namespace DualFrontier.Runtime.Input;

/// <summary>
/// Names a key of Windows by its scan code, which is its place. A virtual key code would not do: it follows
/// the layout, so that on a French keyboard the codes of A and Q change places.
/// </summary>
public static class ScanCodeMapper
{
    // The codes of the rows run from left to right without a gap.
    private const int FirstDigit = 0x02;
    private const int FirstOfTopRow = 0x10;
    private const int FirstOfHomeRow = 0x1E;
    private const int FirstOfBottomRow = 0x2C;
    private const int FirstFunction = 0x3B;

    private static readonly Key[] Digits =
    [
        Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5,
        Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9, Key.Digit0,
    ];

    private static readonly Key[] TopRow =
        [Key.Q, Key.W, Key.E, Key.R, Key.T, Key.Y, Key.U, Key.I, Key.O, Key.P];

    private static readonly Key[] HomeRow = [Key.A, Key.S, Key.D, Key.F, Key.G, Key.H, Key.J, Key.K, Key.L];

    private static readonly Key[] BottomRow = [Key.Z, Key.X, Key.C, Key.V, Key.B, Key.N, Key.M];

    /// <param name="scanCode">The scan code of the key message, without the prefix.</param>
    /// <param name="extended">
    /// Whether the code has the prefix E0. It tells the arrows from the number block, whose codes are the same.
    /// </param>
    public static Key Map(int scanCode, bool extended) => extended ? MapExtended(scanCode) : MapPlain(scanCode);

    private static Key MapPlain(int scanCode) => scanCode switch
    {
        0x01 => Key.Escape,
        >= FirstDigit and < FirstDigit + 10 => Digits[scanCode - FirstDigit],
        0x0E => Key.Backspace,
        0x0F => Key.Tab,
        >= FirstOfTopRow and < FirstOfTopRow + 10 => TopRow[scanCode - FirstOfTopRow],
        0x1C => Key.Enter,
        0x1D => Key.Control,
        >= FirstOfHomeRow and < FirstOfHomeRow + 9 => HomeRow[scanCode - FirstOfHomeRow],
        0x2A or 0x36 => Key.Shift,
        >= FirstOfBottomRow and < FirstOfBottomRow + 7 => BottomRow[scanCode - FirstOfBottomRow],
        0x38 => Key.Alt,
        0x39 => Key.Space,
        >= FirstFunction and < FirstFunction + 10 => Key.F1 + (scanCode - FirstFunction),
        0x57 => Key.F11,
        0x58 => Key.F12,
        _ => Key.Unknown,
    };

    private static Key MapExtended(int scanCode) => scanCode switch
    {
        0x1C => Key.Enter,
        0x1D => Key.Control,
        0x38 => Key.Alt,
        0x47 => Key.Home,
        0x48 => Key.Up,
        0x49 => Key.PageUp,
        0x4B => Key.Left,
        0x4D => Key.Right,
        0x4F => Key.End,
        0x50 => Key.Down,
        0x51 => Key.PageDown,
        0x53 => Key.Delete,
        _ => Key.Unknown,
    };
}
