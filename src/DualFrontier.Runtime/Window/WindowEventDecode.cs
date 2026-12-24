using DualFrontier.Runtime.Input;
using DualFrontier.Runtime.Native.Win32;
using DualFrontier.Runtime.Native.Xcb;

namespace DualFrontier.Runtime.Window;

/// <summary>
/// What the numbers of a window message mean, as functions without a window, so that both backends are
/// tested on every system.
/// </summary>
internal static class WindowEventDecode
{
    /// <summary>
    /// The new size of the window, when a report brings one. A window that is minimised reports 0 by 0, which
    /// is no size for a swapchain, and X11 reports the old size again when the window is only moved.
    /// </summary>
    /// <returns>False when the report must be ignored; the size is the current one then.</returns>
    internal static bool TrySize(
        int candidateWidth, int candidateHeight,
        int currentWidth, int currentHeight,
        out int newWidth, out int newHeight)
    {
        if (candidateWidth > 0 && candidateHeight > 0
            && (candidateWidth != currentWidth || candidateHeight != currentHeight))
        {
            newWidth = candidateWidth;
            newHeight = candidateHeight;
            return true;
        }

        newWidth = currentWidth;
        newHeight = currentHeight;
        return false;
    }

    /// <summary>The <c>lParam</c> of <c>WM_SIZE</c>. Both halves are unsigned, unlike those of a position.</summary>
    internal static void UnpackSizeLParam(long lParam, out int width, out int height)
    {
        width = (int)(lParam & 0xFFFF);
        height = (int)((lParam >> 16) & 0xFFFF);
    }

    /// <summary>
    /// The <c>lParam</c> of a mouse message. Both halves are signed: a position left of the window or above it,
    /// or on a screen left of the first one, is negative.
    /// </summary>
    internal static void UnpackPositionLParam(long lParam, out int x, out int y)
    {
        x = (short)(lParam & 0xFFFF);
        y = (short)((lParam >> 16) & 0xFFFF);
    }

    /// <summary>The <c>lParam</c> of a key message.</summary>
    /// <param name="lParam">The number.</param>
    /// <param name="scanCode">The place of the key; 0 when a program sent the message without one.</param>
    /// <param name="extended">Whether the scan code has the prefix E0.</param>
    /// <param name="wasDown">Whether the key was down before: a press is a repeat then.</param>
    internal static void UnpackKeyLParam(long lParam, out int scanCode, out bool extended, out bool wasDown)
    {
        scanCode = (int)((lParam >> 16) & 0xFF);
        extended = (lParam & (1L << 24)) != 0;
        wasDown = (lParam & (1L << 30)) != 0;
    }

    /// <summary>
    /// Whether Windows gets a system key as well. It must, because Alt+F4 and Alt+Space work through it. F10 is
    /// kept back: Windows would open the menu of the window with it, and the next key would go there.
    /// </summary>
    internal static bool GoesOnToWindows(int virtualKey) => virtualKey != Win32Constants.VK_F10;

    /// <summary>
    /// Whole notches of the wheel. A fine wheel sends parts of one; <paramref name="rest"/> keeps them until
    /// they make a whole.
    /// </summary>
    internal static int TakeNotches(int rawDelta, ref int rest)
    {
        rest += rawDelta;
        int notches = rest / Win32Constants.WHEEL_DELTA;
        rest -= notches * Win32Constants.WHEEL_DELTA;
        return notches;
    }

    /// <summary>
    /// The modifiers without the key they came with: Windows counts a modifier that goes down as held, X11 does
    /// not yet.
    /// </summary>
    internal static KeyModifiers Beside(Key key, KeyModifiers held) => held & ~(key switch
    {
        Key.Shift => KeyModifiers.Shift,
        Key.Control => KeyModifiers.Control,
        Key.Alt => KeyModifiers.Alt,
        _ => KeyModifiers.None,
    });

    /// <summary>The modifiers in the state of an X11 event. Alt is the first of the free modifiers by custom.</summary>
    internal static KeyModifiers ModifiersOfXState(ushort state)
    {
        var held = KeyModifiers.None;
        if ((state & XcbConstants.XCB_MOD_MASK_SHIFT) != 0)
            held |= KeyModifiers.Shift;
        if ((state & XcbConstants.XCB_MOD_MASK_CONTROL) != 0)
            held |= KeyModifiers.Control;
        if ((state & XcbConstants.XCB_MOD_MASK_1) != 0)
            held |= KeyModifiers.Alt;
        return held;
    }

    /// <summary>
    /// Whether an X11 focus event is about the window having the keyboard. While the window manager holds the
    /// keyboard for a moment, as for one of its key combinations, the focus stays where it was. And with the
    /// focus on no window at all, the window under the pointer hears of it without having the focus.
    /// </summary>
    internal static bool IsFocusOfWindow(byte mode, byte detail)
        => !IsGrab(mode) && detail != XcbConstants.XCB_NOTIFY_DETAIL_POINTER;

    /// <summary>
    /// Whether an X11 focus or pointer event comes from a grab: another program took the keyboard or the
    /// pointer, or gave it back, and nothing has moved.
    /// </summary>
    internal static bool IsGrab(byte mode)
        => mode is XcbConstants.XCB_NOTIFY_MODE_GRAB or XcbConstants.XCB_NOTIFY_MODE_UNGRAB;
}
