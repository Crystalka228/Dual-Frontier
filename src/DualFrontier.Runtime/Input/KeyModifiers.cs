namespace DualFrontier.Runtime.Input;

/// <summary>
/// The modifier keys that are held beside a key, left and right alike. The key itself is not among them, so
/// a press of Shift alone carries none. The values are those of <c>DF_DEVBRIDGE_MODIFIER_</c> in
/// <c>df_devbridge.h</c>.
/// </summary>
[Flags]
public enum KeyModifiers
{
    None = 0,
    Shift = 1,
    Control = 2,
    Alt = 4,
}
