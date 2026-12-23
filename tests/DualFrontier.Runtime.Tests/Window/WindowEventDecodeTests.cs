using System.Runtime.InteropServices;
using AwesomeAssertions;
using DualFrontier.Runtime.Input;
using DualFrontier.Runtime.Native.Win32;
using DualFrontier.Runtime.Native.Xcb;
using DualFrontier.Runtime.Window;
using Xunit;

namespace DualFrontier.Runtime.Tests.Window;

/// <summary>What the numbers of a key or mouse message mean, on both systems and without a window.</summary>
public sealed class WindowEventDecodeTests
{
    [Theory]
    [InlineData(0x0064_00C8, 200, 100)]
    [InlineData(0xFFFE_FFFF, -1, -2)]
    [InlineData(0x0000_8300, -32000, 0)]
    public void APosition_IsTwoSignedHalves(long lParam, int x, int y)
    {
        WindowEventDecode.UnpackPositionLParam(lParam, out int seenX, out int seenY);

        (seenX, seenY).Should().Be((x, y));
    }

    // The low half is the number of repeats in one message; the highest bit is set for a release.
    [Theory]
    [InlineData(0x001E_0001, 0x1E, false, false)]
    [InlineData(0x401E_0003, 0x1E, false, true)]
    [InlineData(0x014B_0001, 0x4B, true, false)]
    [InlineData(0xC044_0001, 0x44, false, true)]
    [InlineData(0x0000_0001, 0, false, false)]
    public void AKeyMessage_TellsThePlaceAndWhetherTheKeyWasDown(
        long lParam, int scanCode, bool extended, bool wasDown)
    {
        WindowEventDecode.UnpackKeyLParam(lParam, out int code, out bool prefixed, out bool down);

        (code, prefixed, down).Should().Be((scanCode, extended, wasDown));
    }

    [Theory]
    [InlineData(0x79, false)]   // F10
    [InlineData(0x73, true)]    // F4, which closes the window with Alt
    [InlineData(0x20, true)]    // Space, which opens the menu of the window with Alt
    [InlineData(0x12, true)]    // Alt
    public void OnlyF10_IsKeptFromWindows(int virtualKey, bool goesOn)
        => WindowEventDecode.GoesOnToWindows(virtualKey).Should().Be(goesOn);

    [Fact]
    public void AFineWheel_TurnsOnlyByWholeNotches_AndLosesNothing()
    {
        int rest = 0;

        WindowEventDecode.TakeNotches(120, ref rest).Should().Be(1);
        WindowEventDecode.TakeNotches(-240, ref rest).Should().Be(-2);
        WindowEventDecode.TakeNotches(50, ref rest).Should().Be(0);
        WindowEventDecode.TakeNotches(50, ref rest).Should().Be(0);
        WindowEventDecode.TakeNotches(50, ref rest).Should().Be(1);
        WindowEventDecode.TakeNotches(-30, ref rest).Should().Be(0);
        rest.Should().Be(0);
    }

    // Lock, the third to the fifth free modifier and the buttons stand between them and count for nothing.
    [Theory]
    [InlineData(0x0000, KeyModifiers.None)]
    [InlineData(0x0001, KeyModifiers.Shift)]
    [InlineData(0x0004, KeyModifiers.Control)]
    [InlineData(0x0008, KeyModifiers.Alt)]
    [InlineData(0x000D, KeyModifiers.Shift | KeyModifiers.Control | KeyModifiers.Alt)]
    [InlineData(0x1FF2, KeyModifiers.None)]
    public void TheStateOfAnXEvent_HoldsTheModifiers(int state, KeyModifiers held)
        => WindowEventDecode.ModifiersOfXState((ushort)state).Should().Be(held);

    [Theory]
    [InlineData(Key.Shift, KeyModifiers.Control)]
    [InlineData(Key.Control, KeyModifiers.Shift)]
    [InlineData(Key.A, KeyModifiers.Shift | KeyModifiers.Control)]
    public void AModifier_IsNotHeldBesideItself(Key key, KeyModifiers beside)
        => WindowEventDecode.Beside(key, KeyModifiers.Shift | KeyModifiers.Control).Should().Be(beside);

    // Mode: normal, grab, ungrab, while grabbed. Detail: 3 another window, 5 the pointer is in the window.
    [Theory]
    [InlineData(0, 3, true)]
    [InlineData(3, 3, true)]
    [InlineData(1, 3, false)]
    [InlineData(2, 3, false)]
    [InlineData(0, 5, false)]
    public void AnXFocusEvent_CountsOnlyWhenTheFocusOfTheWindowChanged(byte mode, byte detail, bool counts)
        => WindowEventDecode.IsFocusOfWindow(mode, detail).Should().Be(counts);

    /// <summary>Both systems read or write the whole struct, on a machine with 64 bits.</summary>
    [Fact]
    public void TheStructs_AreAsLongAsTheSystemsSay()
    {
        Marshal.SizeOf<TRACKMOUSEEVENT>().Should().Be(24);
        Marshal.SizeOf<XcbLeaveEvent>().Should().Be(32);
    }
}
