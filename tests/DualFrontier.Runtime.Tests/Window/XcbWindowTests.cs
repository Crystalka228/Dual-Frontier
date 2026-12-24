using System.Runtime.InteropServices;
using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Input;
using DualFrontier.Runtime.Native.Xcb;
using DualFrontier.Runtime.Window;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Runtime.Tests.Window;

/// <summary>
/// The XCB window on a living X server: it opens, is shown, changes its size and closes. The message to close
/// and the change of the size are real traffic of the protocol, so a break between the X event and the state of
/// the window is seen. Its input is tested in <see cref="XcbInputTests"/>.
/// </summary>
public sealed class XcbWindowTests
{
    /// <summary>
    /// Pumps until <paramref name="condition"/> holds or the time is over. X answers a request by an event that
    /// comes later, so one pump would not be enough.
    /// </summary>
    private static bool PumpUntil(XcbWindow window, Func<bool> condition, int budgetMilliseconds = 3000)
    {
        int waited = 0;
        while (waited < budgetMilliseconds)
        {
            window.PumpMessages();
            if (condition())
            {
                return true;
            }
            Thread.Sleep(10);
            waited += 10;
        }
        window.PumpMessages();
        return condition();
    }

    [RequiresXcbFact]
    public void Window_opens_with_the_requested_dimensions()
    {
        var opts = new WindowOptions { Title = "XCB open", Width = 640, Height = 480 };
        var queue = new InputEventQueue();
        using var window = new XcbWindow(opts, queue);

        window.IsOpen.Should().BeTrue();
        window.Width.Should().Be(640);
        window.Height.Should().Be(480);
        window.WindowId.Should().NotBe(0u);
        window.Connection.Should().NotBe(IntPtr.Zero);
    }

    [RequiresXcbFact]
    public void Window_is_created_through_the_platform_factory_on_this_host()
    {
        var opts = new WindowOptions { Title = "XCB factory", Width = 320, Height = 240 };
        var queue = new InputEventQueue();
        using IWindow window = PlatformWindow.Create(opts, queue);

        window.Should().BeOfType<XcbWindow>();
        window.IsOpen.Should().BeTrue();
    }

    [RequiresXcbFact]
    public void Show_and_hide_map_and_unmap_without_error()
    {
        var opts = new WindowOptions { Title = "XCB map", Width = 320, Height = 240 };
        var queue = new InputEventQueue();
        using var window = new XcbWindow(opts, queue);

        window.Show();
        window.PumpMessages();
        window.Hide();
        window.PumpMessages();

        // The pump closes a window whose connection has an error.
        XcbApi.xcb_connection_has_error(window.Connection).Should().Be(0);
        window.IsOpen.Should().BeTrue();
    }

    [RequiresXcbFact]
    public void Delete_window_client_message_closes_the_window()
    {
        var opts = new WindowOptions { Title = "XCB close", Width = 320, Height = 240 };
        var queue = new InputEventQueue();
        using var window = new XcbWindow(opts, queue);
        window.IsOpen.Should().BeTrue();

        SendDeleteWindowMessage(window);

        PumpUntil(window, () => !window.IsOpen).Should().BeTrue(
            "this message is what the button to close sends");
        window.IsOpen.Should().BeFalse();
    }

    [RequiresXcbFact]
    public void Configure_notify_updates_width_and_height()
    {
        var opts = new WindowOptions { Title = "XCB resize", Width = 320, Height = 240 };
        var queue = new InputEventQueue();
        using var window = new XcbWindow(opts, queue);

        // The window is not shown: it hears of its size all the same, and no window manager may change
        // the request.
        ConfigureSize(window, 500, 400);

        PumpUntil(window, () => window.Width == 500 && window.Height == 400).Should().BeTrue(
            "the renderer reads the size from the window when it makes the swapchain anew");

        window.Width.Should().Be(500);
        window.Height.Should().Be(400);
    }

    [RequiresXcbFact]
    public void Configure_notify_publishes_a_resize_event()
    {
        var opts = new WindowOptions { Title = "XCB resize event", Width = 320, Height = 240 };
        var queue = new InputEventQueue();
        using var window = new XcbWindow(opts, queue);

        ConfigureSize(window, 512, 384);
        PumpUntil(window, () => window.Width == 512 && window.Height == 384).Should().BeTrue();

        WindowResizeEvent? resize = DequeueFirst<WindowResizeEvent>(queue);
        resize.Should().NotBeNull("a new size is an event as well");
        resize!.NewWidth.Should().Be(512);
        resize.NewHeight.Should().Be(384);
    }

    [RequiresXcbFact]
    public void Configure_notify_at_unchanged_size_publishes_nothing()
    {
        var opts = new WindowOptions { Title = "XCB resize noop", Width = 320, Height = 240 };
        var queue = new InputEventQueue();
        using var window = new XcbWindow(opts, queue);

        // X sends the same event when a window is only moved.
        ConfigureSize(window, 320, 240);
        PumpUntil(window, () => false, budgetMilliseconds: 300);

        window.Width.Should().Be(320);
        window.Height.Should().Be(240);
        DequeueFirst<WindowResizeEvent>(queue).Should().BeNull();
    }

    [RequiresXcbFact]
    public void Window_creates_a_vulkan_surface()
    {
        var opts = new WindowOptions { Title = "XCB surface", Width = 320, Height = 240 };
        var queue = new InputEventQueue();
        using var window = new XcbWindow(opts, queue);
        using var instance = new VulkanInstance(enableValidation: false);

        using var surface = new VulkanSurface(instance, window);

        surface.Handle.Should().NotBe(IntPtr.Zero);
    }

    [RequiresXcbFact]
    public void Dimensions_outside_the_x11_ushort_range_are_rejected()
    {
        var queue = new InputEventQueue();

        // The request has 16 bits for each, so these would become 0 and 4464 without a word.
        Action tooWide = () => new XcbWindow(
            new WindowOptions { Title = "XCB wide", Width = 65536, Height = 240 }, queue);
        Action tooTall = () => new XcbWindow(
            new WindowOptions { Title = "XCB tall", Width = 320, Height = 70000 }, queue);

        tooWide.Should().Throw<ArgumentOutOfRangeException>();
        tooTall.Should().Throw<ArgumentOutOfRangeException>();
    }

    [RequiresXcbFact]
    public void Non_positive_dimensions_are_rejected()
    {
        var queue = new InputEventQueue();

        Action zeroWidth = () => new XcbWindow(
            new WindowOptions { Title = "XCB zero", Width = 0, Height = 240 }, queue);
        Action negativeHeight = () => new XcbWindow(
            new WindowOptions { Title = "XCB negative", Width = 320, Height = -1 }, queue);

        zeroWidth.Should().Throw<ArgumentOutOfRangeException>();
        negativeHeight.Should().Throw<ArgumentOutOfRangeException>();
    }

    private static void ConfigureSize(XcbWindow window, uint width, uint height)
    {
        var values = new uint[2];
        values[0] = width;
        values[1] = height;
        XcbApi.xcb_configure_window(
            window.Connection,
            window.WindowId,
            (ushort)(XcbConstants.XCB_CONFIG_WINDOW_WIDTH | XcbConstants.XCB_CONFIG_WINDOW_HEIGHT),
            ref values[0]);
        XcbApi.xcb_flush(window.Connection);
    }

    private static void SendDeleteWindowMessage(XcbWindow window)
    {
        uint wmProtocols = InternAtom(window.Connection, "WM_PROTOCOLS");

        var message = new XcbClientMessageEvent
        {
            response_type = XcbConstants.XCB_CLIENT_MESSAGE,
            format = 32,
            sequence = 0,
            window = window.WindowId,
            type = wmProtocols,
            data0 = window.WmDeleteWindowAtom,
        };

        // libxcb reads 32 bytes of every event.
        const int XcbEventBytes = 32;
        IntPtr buffer = Marshal.AllocHGlobal(XcbEventBytes);
        try
        {
            for (int i = 0; i < XcbEventBytes; i++)
            {
                Marshal.WriteByte(buffer, i, 0);
            }
            Marshal.StructureToPtr(message, buffer, fDeleteOld: false);
            XcbApi.xcb_send_event(
                window.Connection, propagate: false, destination: window.WindowId,
                event_mask: 0, @event: buffer);
            XcbApi.xcb_flush(window.Connection);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static uint InternAtom(IntPtr connection, string name)
    {
        XcbInternAtomCookie cookie = XcbApi.xcb_intern_atom(
            connection, only_if_exists: false, (ushort)name.Length, name);
        IntPtr reply = XcbApi.xcb_intern_atom_reply(connection, cookie, IntPtr.Zero);
        try
        {
            return Marshal.PtrToStructure<XcbInternAtomReply>(reply).atom;
        }
        finally
        {
            XcbApi.free(reply);
        }
    }

    private static T? DequeueFirst<T>(InputEventQueue queue) where T : class, IInputEvent
    {
        while (queue.TryDequeue(out IInputEvent? evt))
        {
            if (evt is T match)
            {
                return match;
            }
        }
        return null;
    }
}
