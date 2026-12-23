using System;
using System.Linq;
using AwesomeAssertions;
using DualFrontier.Runtime.Input;
using Xunit;

namespace DualFrontier.Runtime.Tests.Input;

/// <summary>
/// A key is named by its place: the table of both systems, the scan code of Windows with its prefix and the
/// name of the place in an X11 keymap.
/// </summary>
public sealed class KeyPlaceTests
{
    // Key, scan code of Windows (0xE0.. with the prefix), names in X11.
    private static readonly (Key Key, int[] ScanCodes, string[] Names)[] Places =
    [
        (Key.Escape, [0x01], ["ESC"]),
        (Key.F1, [0x3B], ["FK01"]), (Key.F2, [0x3C], ["FK02"]), (Key.F3, [0x3D], ["FK03"]),
        (Key.F4, [0x3E], ["FK04"]), (Key.F5, [0x3F], ["FK05"]), (Key.F6, [0x40], ["FK06"]),
        (Key.F7, [0x41], ["FK07"]), (Key.F8, [0x42], ["FK08"]), (Key.F9, [0x43], ["FK09"]),
        (Key.F10, [0x44], ["FK10"]), (Key.F11, [0x57], ["FK11"]), (Key.F12, [0x58], ["FK12"]),
        (Key.Digit1, [0x02], ["AE01"]), (Key.Digit2, [0x03], ["AE02"]), (Key.Digit3, [0x04], ["AE03"]),
        (Key.Digit4, [0x05], ["AE04"]), (Key.Digit5, [0x06], ["AE05"]), (Key.Digit6, [0x07], ["AE06"]),
        (Key.Digit7, [0x08], ["AE07"]), (Key.Digit8, [0x09], ["AE08"]), (Key.Digit9, [0x0A], ["AE09"]),
        (Key.Digit0, [0x0B], ["AE10"]), (Key.Backspace, [0x0E], ["BKSP"]),
        (Key.Tab, [0x0F], ["TAB"]),
        (Key.Q, [0x10], ["AD01"]), (Key.W, [0x11], ["AD02"]), (Key.E, [0x12], ["AD03"]),
        (Key.R, [0x13], ["AD04"]), (Key.T, [0x14], ["AD05"]), (Key.Y, [0x15], ["AD06"]),
        (Key.U, [0x16], ["AD07"]), (Key.I, [0x17], ["AD08"]), (Key.O, [0x18], ["AD09"]),
        (Key.P, [0x19], ["AD10"]),
        (Key.A, [0x1E], ["AC01"]), (Key.S, [0x1F], ["AC02"]), (Key.D, [0x20], ["AC03"]),
        (Key.F, [0x21], ["AC04"]), (Key.G, [0x22], ["AC05"]), (Key.H, [0x23], ["AC06"]),
        (Key.J, [0x24], ["AC07"]), (Key.K, [0x25], ["AC08"]), (Key.L, [0x26], ["AC09"]),
        (Key.Z, [0x2C], ["AB01"]), (Key.X, [0x2D], ["AB02"]), (Key.C, [0x2E], ["AB03"]),
        (Key.V, [0x2F], ["AB04"]), (Key.B, [0x30], ["AB05"]), (Key.N, [0x31], ["AB06"]),
        (Key.M, [0x32], ["AB07"]),
        (Key.Enter, [0x1C, 0xE01C], ["RTRN", "KPEN"]),
        (Key.Shift, [0x2A, 0x36], ["LFSH", "RTSH"]),
        (Key.Control, [0x1D, 0xE01D], ["LCTL", "RCTL"]),
        (Key.Alt, [0x38, 0xE038], ["LALT", "RALT", "ALGR"]),
        (Key.Space, [0x39], ["SPCE"]),
        (Key.Left, [0xE04B], ["LEFT"]), (Key.Right, [0xE04D], ["RGHT"]),
        (Key.Up, [0xE048], ["UP"]), (Key.Down, [0xE050], ["DOWN"]),
        (Key.Home, [0xE047], ["HOME"]), (Key.End, [0xE04F], ["END"]),
        (Key.PageUp, [0xE049], ["PGUP"]), (Key.PageDown, [0xE051], ["PGDN"]),
        (Key.Delete, [0xE053], ["DELE"]),
    ];

    [Fact]
    public void EveryKey_HasItsPlaceOnBothSystems()
    {
        Places.Select(place => place.Key).Should()
            .BeEquivalentTo(Enum.GetValues<Key>().Where(key => key != Key.Unknown));
        foreach ((Key key, int[] scanCodes, string[] names) in Places)
        {
            foreach (int code in scanCodes)
                ScanCodeMapper.Map(code & 0xFF, extended: code > 0xFF).Should().Be(key, $"scan code {code:X}");
            foreach (string name in names)
                XkbKeyNameMapper.Map(name).Should().Be(key, name);
        }
    }

    /// <summary>
    /// The number block shares its codes with the arrows, and an extended Shift is one that the keyboard makes up
    /// around an arrow.
    /// </summary>
    [Fact]
    public void EveryOtherScanCode_IsNoKey()
    {
        int[] known = Places.SelectMany(place => place.ScanCodes).ToArray();

        for (int code = 0; code <= 0xFF; code++)
        {
            if (!known.Contains(code))
                ScanCodeMapper.Map(code, extended: false).Should().Be(Key.Unknown, $"scan code {code:X}");
            if (!known.Contains(0xE000 | code))
                ScanCodeMapper.Map(code, extended: true).Should().Be(Key.Unknown, $"scan code E0{code:X}");
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("FK13")]
    [InlineData("AE11")]
    [InlineData("AD11")]
    [InlineData("AC10")]
    [InlineData("AB08")]
    [InlineData("LSGT")]
    [InlineData("KP7")]
    [InlineData("LVL3")]
    [InlineData("ac01")]
    public void AnyOtherName_IsNoKey(string name) => XkbKeyNameMapper.Map(name).Should().Be(Key.Unknown);
}
