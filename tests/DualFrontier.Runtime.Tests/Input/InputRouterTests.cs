using System;
using System.Collections.Generic;
using AwesomeAssertions;
using DualFrontier.Launcher;
using DualFrontier.Runtime.Input;
using DualFrontier.Runtime.Window;
using Xunit;

namespace DualFrontier.Runtime.Tests.Input;

/// <summary>Where the events of the window go: to the screen that is open, in order, and nowhere otherwise.</summary>
public sealed class InputRouterTests
{
    private readonly InputEventQueue _queue = new();
    private readonly RecordingScreen _screen = new();
    private readonly List<bool> _focus = new();

    [Fact]
    public void WithoutAScreen_TheQueueIsEmptied_AndTheFocusIsStillTold()
    {
        var router = new InputRouter(_queue, screen: null, _focus.Add);
        Send(new KeyPressedEvent(Key.F10), new WindowFocusEvent(true), new MouseMovedEvent(1, 2), new WindowFocusEvent(false));

        router.Route().Should().Be(0);

        _queue.Count.Should().Be(0);
        _focus.Should().Equal(true, false);
    }

    [Fact]
    public void AClosedScreen_SeesOnlyPressesOfKeys_ToFindTheOneThatOpensIt()
    {
        var router = new InputRouter(_queue, _screen);
        Send(
            new MouseMovedEvent(1, 2), new MouseButtonEvent(MouseButton.Left, true, 1, 2), new KeyReleasedEvent(Key.F10),
            new KeyPressedEvent(Key.F10, KeyModifiers.None, Repeat: true), new KeyPressedEvent(Key.A));

        router.Route().Should().Be(0);

        _screen.Taken.Should().Equal(new KeyPressedEvent(Key.A));
        _queue.Count.Should().Be(0);
    }

    [Fact]
    public void AnOpenScreen_TakesEverythingInOrder_FromThePressThatOpensItToTheOneThatClosesIt()
    {
        var router = new InputRouter(_queue, _screen, _focus.Add);
        IInputEvent[] whileOpen =
        [
            new KeyPressedEvent(Key.F10), new KeyReleasedEvent(Key.F10), new MouseMovedEvent(5, 6),
            new MouseButtonEvent(MouseButton.Left, true, 5, 6), new MouseWheelEvent(-1, 5, 6), new PointerLeftEvent(),
            new WindowFocusEvent(false), new WindowResizeEvent(800, 600), new KeyPressedEvent(Key.F10),
        ];
        Send(new MouseMovedEvent(1, 1));
        Send(whileOpen);
        Send(new KeyReleasedEvent(Key.F10), new MouseMovedEvent(2, 2));

        router.Route().Should().Be(whileOpen.Length);

        _screen.IsOpen.Should().BeFalse();
        _screen.Taken.Should().Equal(whileOpen);
        _focus.Should().Equal(false);
    }

    [Fact]
    public void AFrameWithoutEvents_AllocatesNothing()
    {
        var router = new InputRouter(_queue, _screen, _focus.Add);
        Send(new KeyPressedEvent(Key.F10));
        router.Route();
        long before = GC.GetAllocatedBytesForCurrentThread();

        for (int i = 0; i < 1000; i++)
            router.Route();

        (GC.GetAllocatedBytesForCurrentThread() - before).Should().Be(0);
    }

    private void Send(params IInputEvent[] events)
    {
        foreach (IInputEvent input in events)
            _queue.Enqueue(input);
    }

    /// <summary>Opens and closes with F10 and keeps what it is given.</summary>
    private sealed class RecordingScreen : IInputScreen
    {
        public bool IsOpen { get; private set; }

        public List<IInputEvent> Taken { get; } = new();

        public void Take(IInputEvent input)
        {
            Taken.Add(input);
            if (input is KeyPressedEvent { Key: Key.F10 })
                IsOpen = !IsOpen;
        }
    }
}
