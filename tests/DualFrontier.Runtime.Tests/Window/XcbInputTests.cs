using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using AwesomeAssertions;
using DualFrontier.Runtime.Input;
using DualFrontier.Runtime.Native.Xcb;
using DualFrontier.Runtime.Window;
using Xunit;

namespace DualFrontier.Runtime.Tests.Window;

/// <summary>
/// The events of the XCB window, from keys and a mouse that a real X server believes in. The display is one of
/// its own, because the keys go to whatever has the focus there.
/// </summary>
public sealed class XcbInputTests : IClassFixture<XcbInputTests.Display>, IDisposable
{
    // The numbers of the keys on this server; the window itself does not know them.
    private const byte KeyA = 38;
    private const byte KeyTab = 23;
    private const byte KeyShift = 50;
    private const byte KeyControl = 37;
    private const byte KeyAlt = 64;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly Display _display;
    private readonly InputEventQueue _queue = new();
    private readonly XcbWindow _window;
    private readonly XServerHand _hand;

    public XcbInputTests(Display display)
    {
        _display = display;
        _hand = new XServerHand(display.Name);
        _hand.Focus(_hand.Root);
        _hand.MoveTo(1200, 700);
        _window = Open();
    }

    public void Dispose()
    {
        _hand.Dispose();
        _window.Dispose();
    }

    [RequiresVirtualDisplayTheory]
    [InlineData("us")]
    [InlineData("ru")]
    [InlineData("fr")]
    public void AKeyHasTheNameOfItsPlace_UnderEveryLayout(string layout)
    {
        _display.UseLayout(layout);
        using XcbWindow window = Open();
        _hand.Focus(window.WindowId);
        Until(window, () => TryTake<WindowFocusEvent>(out _));

        foreach ((byte code, Key key) in new (byte, Key)[]
                 {
                     (24, Key.Q), (KeyA, Key.A), (52, Key.Z), (10, Key.Digit1), (19, Key.Digit0), (36, Key.Enter),
                     (104, Key.Enter), (9, Key.Escape), (KeyTab, Key.Tab), (65, Key.Space), (67, Key.F1),
                     (76, Key.F10), (96, Key.F12), (111, Key.Up), (116, Key.Down), (113, Key.Left), (114, Key.Right),
                 })
        {
            _hand.Key(code, down: true);
            _hand.Key(code, down: false);
            Until(window, () => _queue.Count == 2);

            TakeAll().Should().Equal(new KeyPressedEvent(key), new KeyReleasedEvent(key));
        }
        _display.UseLayout("us");
    }

    [RequiresVirtualDisplayFact]
    public void AHeldKey_IsOnePressAndRepeats_AndOneRelease()
    {
        TakeTheFocus();

        _hand.Key(KeyA, down: true);
        Until(_window, () => _queue.Count >= 4);
        _hand.Key(KeyA, down: false);
        Until(_window, () => _queue.TryDequeue(out IInputEvent? next) && Seen(next) is KeyReleasedEvent);

        _seen[0].Should().Be(new KeyPressedEvent(Key.A));
        _seen[1..^1].Should().HaveCountGreaterThan(2)
            .And.OnlyContain(input => input.Equals(new KeyPressedEvent(Key.A, KeyModifiers.None, true)));

        _hand.Key(KeyA, down: true);
        _hand.Key(KeyA, down: false);
        Until(_window, () => _queue.Count == 2);
        TakeAll()[0].Should().Be(new KeyPressedEvent(Key.A), "it had been released");
    }

    /// <summary>A key that was pressed for another window and is held while this one gets the focus.</summary>
    [RequiresVirtualDisplayFact]
    public void AKeyThatWasDownBeforeTheFocusCame_IsARepeat()
    {
        _hand.Key(KeyA, down: true);
        TakeTheFocus();
        Until(_window, () => _queue.Count >= 1);
        _hand.Key(KeyA, down: false);

        TakeAll()[0].Should().Be(new KeyPressedEvent(Key.A, KeyModifiers.None, Repeat: true));
    }

    [RequiresVirtualDisplayFact]
    public void AKey_CarriesTheModifiersHeldBesideIt()
    {
        TakeTheFocus();

        foreach (byte code in new[] { KeyShift, KeyControl, KeyAlt, KeyTab })
            _hand.Key(code, down: true);
        foreach (byte code in new[] { KeyTab, KeyAlt, KeyControl, KeyShift })
            _hand.Key(code, down: false);
        Until(_window, () => _queue.Count >= 8);

        TakeAll().OfType<KeyPressedEvent>().Should().Equal(
            new KeyPressedEvent(Key.Shift),
            new KeyPressedEvent(Key.Control, KeyModifiers.Shift),
            new KeyPressedEvent(Key.Alt, KeyModifiers.Shift | KeyModifiers.Control),
            new KeyPressedEvent(Key.Tab, KeyModifiers.Shift | KeyModifiers.Control | KeyModifiers.Alt));
    }

    [RequiresVirtualDisplayFact]
    public void TheMouse_SaysWhereItIsWithEveryEvent_AndWhenItLeaves()
    {
        _hand.MoveTo(100, 50);
        foreach (byte button in new byte[]
                 {
                     XcbConstants.XCB_BUTTON_LEFT, XcbConstants.XCB_BUTTON_RIGHT, XcbConstants.XCB_BUTTON_MIDDLE,
                     XcbConstants.XCB_BUTTON_WHEEL_UP, XcbConstants.XCB_BUTTON_WHEEL_DOWN,
                 })
        {
            _hand.Button(button, down: true);
            _hand.Button(button, down: false);
        }
        _hand.MoveTo(900, 600);
        Until(_window, () => _queue.TryDequeue(out IInputEvent? next) && Seen(next) is PointerLeftEvent);

        _seen.Should().Equal(
            new MouseMovedEvent(100, 50),
            new MouseButtonEvent(MouseButton.Left, true, 100, 50), new MouseButtonEvent(MouseButton.Left, false, 100, 50),
            new MouseButtonEvent(MouseButton.Right, true, 100, 50), new MouseButtonEvent(MouseButton.Right, false, 100, 50),
            new MouseButtonEvent(MouseButton.Middle, true, 100, 50), new MouseButtonEvent(MouseButton.Middle, false, 100, 50),
            new MouseWheelEvent(1, 100, 50), new MouseWheelEvent(-1, 100, 50),
            new PointerLeftEvent());
    }

    [RequiresVirtualDisplayFact]
    public void AWindowWithoutTheFocus_SaysNothingOfIt_UntilItComesAndGoes()
    {
        // The pointer in the window is what a server without a window manager tells of besides.
        _hand.MoveTo(100, 50);
        Until(_window, () => TryTake<MouseMovedEvent>(out _));
        _queue.Count.Should().Be(0);

        _hand.Focus(_window.WindowId);
        _hand.Focus(_hand.Root);
        _hand.Focus(_window.WindowId);
        Until(_window, () => _queue.Count >= 3);

        TakeAll().Should().Equal(
            new WindowFocusEvent(true), new WindowFocusEvent(false), new WindowFocusEvent(true));
    }

    [RequiresVirtualDisplayFact]
    public void AFrameWithoutEvents_AllocatesNothing()
    {
        for (int i = 0; i < 100; i++)
            _window.PumpMessages();
        TakeAll();
        long before = GC.GetAllocatedBytesForCurrentThread();

        for (int i = 0; i < 1000; i++)
            _window.PumpMessages();

        (GC.GetAllocatedBytesForCurrentThread() - before).Should().Be(0);
    }

    private readonly List<IInputEvent> _seen = new();

    private IInputEvent Seen(IInputEvent? input)
    {
        _seen.Add(input!);
        return input!;
    }

    private XcbWindow Open()
    {
        var window = new XcbWindow(new WindowOptions { Title = "input", Width = 640, Height = 480 }, _queue, _display.Name);
        window.Show();
        Until(window, () => IsShown(window));
        TakeAll();
        return window;
    }

    /// <summary>The focus can go only to a window that is shown, and the server shows it in its own time.</summary>
    private bool IsShown(XcbWindow window)
    {
        _hand.Focus(window.WindowId);
        Thread.Sleep(20);
        window.PumpMessages();
        if (!TryTake<WindowFocusEvent>(out _))
            return false;
        _hand.Focus(_hand.Root);
        Until(window, () => TryTake<WindowFocusEvent>(out _));
        return true;
    }

    private void TakeTheFocus()
    {
        _hand.Focus(_window.WindowId);
        Until(_window, () => TryTake<WindowFocusEvent>(out _));
    }

    private bool TryTake<T>(out T? found) where T : class, IInputEvent
    {
        found = null;
        while (found is null && _queue.TryDequeue(out IInputEvent? input))
            found = input as T;
        return found is not null;
    }

    private List<IInputEvent> TakeAll()
    {
        var all = new List<IInputEvent>();
        while (_queue.TryDequeue(out IInputEvent? input))
            all.Add(input!);
        return all;
    }

    private static void Until(XcbWindow window, Func<bool> done)
    {
        long start = Stopwatch.GetTimestamp();
        while (true)
        {
            window.PumpMessages();
            if (done())
                return;
            Stopwatch.GetElapsedTime(start).Should().BeLessThan(Patience, "the server has to answer");
            Thread.Sleep(1);
        }
    }

    /// <summary>The display of this class, made with its first use: skipped tests need none.</summary>
    public sealed class Display : IDisposable
    {
        private readonly Lazy<VirtualDisplay> _server = new(() => new VirtualDisplay());

        public string Name => _server.Value.Name;

        /// <summary>Switches the layout of the whole display, as a player does with the one of the desktop.</summary>
        public void UseLayout(string layout)
        {
            using Process set = Process.Start("setxkbmap", ["-display", Name, "-layout", layout]);
            set.WaitForExit();
            set.ExitCode.Should().Be(0);
        }

        public void Dispose()
        {
            if (_server.IsValueCreated)
                _server.Value.Dispose();
        }
    }
}
