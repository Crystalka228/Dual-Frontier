using System.Runtime.InteropServices;
using System.Text;
using DualFrontier.Core.Interop;
using DualFrontier.Runtime.Input;
using DualFrontier.Runtime.Native;
using DualFrontier.Runtime.Native.Vulkan;
using DualFrontier.Runtime.Native.Xcb;

namespace DualFrontier.Runtime.Window;

/// <summary>
/// The window on Linux, over XCB; a Wayland session is reached through XWayland. It owns the connection to
/// the display and the window, and every call belongs to the thread that created it.
/// </summary>
public sealed class XcbWindow : IWindow
{
    private const string InstallLibraries =
        "install libxcb, libxkbcommon and libxkbcommon-x11 from the packages of your system";

    // Key codes are one byte.
    private const int KeyCodes = 256;

    private readonly WindowOptions _options;
    private readonly string? _display;

    // By key code. A layout that is switched changes what a key writes and not where it is, so the names of the
    // start stay right.
    private readonly Key[] _keys = new Key[KeyCodes];

    // By key code, what the server says is held.
    private readonly bool[] _down = new bool[KeyCodes];

    private IntPtr _connection;
    private uint _window;
    private uint _wmDeleteWindowAtom;
    private uint _wmProtocolsAtom;
    private bool _isOpen;
    private int _currentWidth;
    private int _currentHeight;

    public int Width => _currentWidth;
    public int Height => _currentHeight;
    public bool IsOpen => _isOpen;

    internal InputEventQueue InputQueue { get; }

    // These let a test drive the server.
    internal IntPtr Connection => _connection;

    internal uint WindowId => _window;

    internal uint WmDeleteWindowAtom => _wmDeleteWindowAtom;

    /// <exception cref="CannotStartException">A library is missing, or no display answers.</exception>
    public XcbWindow(WindowOptions options, InputEventQueue inputQueue)
        : this(options, inputQueue, display: null)
    {
    }

    /// <param name="options">What to open.</param>
    /// <param name="inputQueue">Where the events go.</param>
    /// <param name="display">The display to open it on; null for the one that the variable DISPLAY names.</param>
    internal XcbWindow(WindowOptions options, InputEventQueue inputQueue, string? display)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(inputQueue);

        // The request carries 16 bits for each: a larger size would wrap, and the server reports a refusal
        // only later, on a window this object already calls open.
        ArgumentOutOfRangeException.ThrowIfLessThan(options.Width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.Height, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.Width, ushort.MaxValue);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.Height, ushort.MaxValue);

        _options = options;
        _display = display;
        _currentWidth = options.Width;
        _currentHeight = options.Height;
        InputQueue = inputQueue;

        // All of them before the first call, so that nothing is open when one is missing.
        SystemLibrary.Require(XcbApi.XcbLib, InstallLibraries);
        SystemLibrary.Require(XkbApi.XkbLib, InstallLibraries);
        SystemLibrary.Require(XkbApi.XkbX11Lib, InstallLibraries);
        InitializeXcb();
    }

    private void InitializeXcb()
    {
        _connection = XcbApi.xcb_connect(_display, out int screenNumber);
        if (_connection == IntPtr.Zero || XcbApi.xcb_connection_has_error(_connection) != 0)
        {
            // A failed connection is an object too and has to be released.
            int code = _connection == IntPtr.Zero ? -1 : XcbApi.xcb_connection_has_error(_connection);
            if (_connection != IntPtr.Zero)
            {
                XcbApi.xcb_disconnect(_connection);
                _connection = IntPtr.Zero;
            }
            throw NoDisplay(_display ?? Environment.GetEnvironmentVariable("DISPLAY"), code);
        }

        // Nobody can dispose an object whose constructor threw, so it rolls back itself.
        try
        {
            XcbScreen screen = FindScreen(screenNumber);

            _window = XcbApi.xcb_generate_id(_connection);

            // In the order of the mask bits, the lowest first.
            var values = new uint[2];
            values[0] = screen.black_pixel;
            values[1] = XcbConstants.XCB_EVENT_MASK_STRUCTURE_NOTIFY
                | XcbConstants.XCB_EVENT_MASK_KEY_PRESS
                | XcbConstants.XCB_EVENT_MASK_KEY_RELEASE
                | XcbConstants.XCB_EVENT_MASK_BUTTON_PRESS
                | XcbConstants.XCB_EVENT_MASK_BUTTON_RELEASE
                | XcbConstants.XCB_EVENT_MASK_POINTER_MOTION
                | XcbConstants.XCB_EVENT_MASK_LEAVE_WINDOW
                | XcbConstants.XCB_EVENT_MASK_KEYMAP_STATE
                | XcbConstants.XCB_EVENT_MASK_FOCUS_CHANGE;

            XcbApi.xcb_create_window(
                _connection,
                depth: XcbConstants.XCB_COPY_FROM_PARENT,
                wid: _window,
                parent: screen.root,
                x: 0,
                y: 0,
                width: (ushort)_options.Width,
                height: (ushort)_options.Height,
                border_width: 0,
                @class: XcbConstants.XCB_WINDOW_CLASS_INPUT_OUTPUT,
                visual: screen.root_visual,
                value_mask: XcbConstants.XCB_CW_BACK_PIXEL | XcbConstants.XCB_CW_EVENT_MASK,
                value_list: ref values[0]);

            RegisterCloseProtocol();
            SetTitle(_options.Title);
            NameKeys();
            AskForRepeatsWithoutReleases();

            XcbApi.xcb_flush(_connection);
            _isOpen = true;
        }
        catch
        {
            RollbackXcbInitialization();
            throw;
        }
    }

    internal static CannotStartException NoDisplay(string? display, int error)
        => new(
            string.IsNullOrEmpty(display)
                ? "there is no display to open a window on (DISPLAY is not set)"
                : $"the display '{display}' does not answer (xcb_connect error {error})",
            "start the game from a graphical session");

    /// <summary>
    /// The screen that <c>xcb_connect</c> reported. A window on another one would get a visual that does not
    /// fit its root.
    /// </summary>
    private XcbScreen FindScreen(int screenNumber)
    {
        IntPtr setup = XcbApi.xcb_get_setup(_connection);
        if (setup == IntPtr.Zero)
        {
            throw new InvalidOperationException("xcb_get_setup returned null; the X connection is unusable.");
        }

        XcbScreenIterator iterator = XcbApi.xcb_setup_roots_iterator(setup);
        for (int i = 0; i < screenNumber && iterator.rem > 0; i++)
        {
            XcbApi.xcb_screen_next(ref iterator);
        }
        if (iterator.rem <= 0 || iterator.data == IntPtr.Zero)
        {
            throw new InvalidOperationException(
                $"X screen {screenNumber} not present in the server setup.");
        }

        return Marshal.PtrToStructure<XcbScreen>(iterator.data);
    }

    /// <summary>
    /// Asks the window manager to send a message when the user closes the window. Without it the window
    /// manager cuts the client off, and no shutdown runs.
    /// </summary>
    private void RegisterCloseProtocol()
    {
        _wmProtocolsAtom = InternAtom("WM_PROTOCOLS");
        _wmDeleteWindowAtom = InternAtom("WM_DELETE_WINDOW");

        uint deleteAtom = _wmDeleteWindowAtom;
        IntPtr buffer = Marshal.AllocHGlobal(sizeof(uint));
        try
        {
            Marshal.WriteInt32(buffer, (int)deleteAtom);
            XcbApi.xcb_change_property(
                _connection,
                XcbConstants.XCB_PROP_MODE_REPLACE,
                _window,
                _wmProtocolsAtom,
                XcbConstants.XCB_ATOM_ATOM,
                format: 32,
                data_len: 1,
                data: buffer);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private uint InternAtom(string name)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(name);
        XcbInternAtomCookie cookie = XcbApi.xcb_intern_atom(
            _connection, only_if_exists: false, (ushort)utf8.Length, name);

        IntPtr reply = XcbApi.xcb_intern_atom_reply(_connection, cookie, IntPtr.Zero);
        if (reply == IntPtr.Zero)
        {
            throw new InvalidOperationException($"xcb_intern_atom failed for '{name}'.");
        }
        try
        {
            return Marshal.PtrToStructure<XcbInternAtomReply>(reply).atom;
        }
        finally
        {
            XcbApi.free(reply);
        }
    }

    /// <summary>Sets the title for window managers that read UTF-8, and the older property for the rest.</summary>
    private void SetTitle(string title)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(title);
        uint netWmName = InternAtom("_NET_WM_NAME");
        uint utf8String = InternAtom("UTF8_STRING");

        IntPtr buffer = Marshal.AllocHGlobal(utf8.Length == 0 ? 1 : utf8.Length);
        try
        {
            Marshal.Copy(utf8, 0, buffer, utf8.Length);
            XcbApi.xcb_change_property(
                _connection, XcbConstants.XCB_PROP_MODE_REPLACE, _window,
                netWmName, utf8String, format: 8, data_len: (uint)utf8.Length, data: buffer);
            XcbApi.xcb_change_property(
                _connection, XcbConstants.XCB_PROP_MODE_REPLACE, _window,
                XcbConstants.XCB_ATOM_WM_NAME, XcbConstants.XCB_ATOM_STRING,
                format: 8, data_len: (uint)utf8.Length, data: buffer);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>
    /// Fills the table from key codes to keys. Throws rather than leave the keyboard out: a window that reports
    /// no key would show the fault much later.
    /// </summary>
    private void NameKeys()
    {
        if (XkbApi.xkb_x11_setup_xkb_extension(
                _connection,
                XkbApi.XKB_X11_MIN_MAJOR_XKB_VERSION,
                XkbApi.XKB_X11_MIN_MINOR_XKB_VERSION,
                XkbApi.XKB_X11_SETUP_XKB_EXTENSION_NO_FLAGS,
                IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) == 0)
        {
            throw new InvalidOperationException(
                "xkb_x11_setup_xkb_extension failed; the X server does not offer the XKB extension.");
        }

        IntPtr context = XkbApi.xkb_context_new(XkbApi.XKB_CONTEXT_NO_FLAGS);
        if (context == IntPtr.Zero)
        {
            throw new InvalidOperationException("xkb_context_new failed.");
        }

        IntPtr keymap = IntPtr.Zero;
        try
        {
            int deviceId = XkbApi.xkb_x11_get_core_keyboard_device_id(_connection);
            if (deviceId == XkbApi.XKB_INVALID_DEVICE_ID)
            {
                throw new InvalidOperationException("xkb_x11_get_core_keyboard_device_id failed.");
            }

            keymap = XkbApi.xkb_x11_keymap_new_from_device(
                context, _connection, deviceId, XkbApi.XKB_KEYMAP_COMPILE_NO_FLAGS);
            if (keymap == IntPtr.Zero)
            {
                throw new InvalidOperationException("xkb_x11_keymap_new_from_device failed.");
            }

            for (int code = 0; code < KeyCodes; code++)
            {
                string? name = Marshal.PtrToStringUTF8(XkbApi.xkb_keymap_key_get_name(keymap, (uint)code));
                _keys[code] = name is null ? Key.Unknown : XkbKeyNameMapper.Map(name);
            }
        }
        finally
        {
            if (keymap != IntPtr.Zero)
            {
                XkbApi.xkb_keymap_unref(keymap);
            }
            XkbApi.xkb_context_unref(context);
        }
    }

    /// <summary>
    /// A held key arrives as presses alone from here on, so that a press of a key that is down is a repeat. A
    /// server that does not do it is no reason to refuse the start: a held key then looks like one that is
    /// pressed again and again.
    /// </summary>
    private void AskForRepeatsWithoutReleases()
    {
        const uint Flag = XkbApi.XCB_XKB_PER_CLIENT_FLAG_DETECTABLE_AUTO_REPEAT;
        XcbXkbPerClientFlagsCookie cookie = XkbApi.xcb_xkb_per_client_flags(
            _connection, XkbApi.XCB_XKB_ID_USE_CORE_KBD, change: Flag, value: Flag,
            ctrlsToChange: 0, autoCtrls: 0, autoCtrlsValues: 0);
        XcbApi.free(XkbApi.xcb_xkb_per_client_flags_reply(_connection, cookie, IntPtr.Zero));
    }

    /// <summary>What <see cref="Dispose"/> does, for a constructor that fails.</summary>
    private void RollbackXcbInitialization()
    {
        if (_window != 0 && _connection != IntPtr.Zero)
        {
            XcbApi.xcb_destroy_window(_connection, _window);
            XcbApi.xcb_flush(_connection);
            _window = 0;
        }
        if (_connection != IntPtr.Zero)
        {
            XcbApi.xcb_disconnect(_connection);
            _connection = IntPtr.Zero;
        }
        _isOpen = false;
    }

    public void Show()
    {
        XcbApi.xcb_map_window(_connection, _window);
        XcbApi.xcb_flush(_connection);
    }

    public void Hide()
    {
        XcbApi.xcb_unmap_window(_connection, _window);
        XcbApi.xcb_flush(_connection);
    }

    public void PumpMessages()
    {
        if (_connection == IntPtr.Zero)
        {
            return;
        }

        // Nothing arrives on a dead connection any more, and the main loop must be able to end.
        if (XcbApi.xcb_connection_has_error(_connection) != 0)
        {
            _isOpen = false;
            return;
        }

        IntPtr eventPtr;
        while ((eventPtr = XcbApi.xcb_poll_for_event(_connection)) != IntPtr.Zero)
        {
            try
            {
                DispatchEvent(eventPtr);
            }
            finally
            {
                XcbApi.free(eventPtr);
            }
        }
    }

    private void DispatchEvent(IntPtr eventPtr)
    {
        byte rawType = Marshal.ReadByte(eventPtr);
        // The high bit marks an event that a client sent, and the message of the window manager is one.
        byte type = (byte)(rawType & XcbConstants.XCB_RESPONSE_TYPE_MASK);

        switch (type)
        {
            case XcbConstants.XCB_CLIENT_MESSAGE:
            {
                var message = Marshal.PtrToStructure<XcbClientMessageEvent>(eventPtr);
                if (message.type == _wmProtocolsAtom && message.data0 == _wmDeleteWindowAtom)
                {
                    _isOpen = false;
                }
                break;
            }

            case XcbConstants.XCB_CONFIGURE_NOTIFY:
            {
                var configure = Marshal.PtrToStructure<XcbConfigureNotifyEvent>(eventPtr);
                // The renderer reads the size from here when it rebuilds the swapchain.
                if (WindowEventDecode.TrySize(
                        configure.width, configure.height, _currentWidth, _currentHeight,
                        out int newWidth, out int newHeight))
                {
                    _currentWidth = newWidth;
                    _currentHeight = newHeight;
                    InputQueue.Enqueue(new WindowResizeEvent(newWidth, newHeight));
                }
                break;
            }

            case XcbConstants.XCB_KEY_PRESS:
                DispatchKey(eventPtr, pressed: true);
                break;

            case XcbConstants.XCB_KEY_RELEASE:
                DispatchKey(eventPtr, pressed: false);
                break;

            case XcbConstants.XCB_KEYMAP_NOTIFY:
                // It follows when the window gets the focus: a key can have gone down or up elsewhere. The first
                // byte is the kind of the event, and no key has a code that would stand there.
                for (int code = 8; code < KeyCodes; code++)
                {
                    _down[code] = (Marshal.ReadByte(eventPtr, code / 8) & (1 << (code % 8))) != 0;
                }
                break;

            case XcbConstants.XCB_BUTTON_PRESS:
                DispatchButton(eventPtr, pressed: true);
                break;

            case XcbConstants.XCB_BUTTON_RELEASE:
                DispatchButton(eventPtr, pressed: false);
                break;

            case XcbConstants.XCB_MOTION_NOTIFY:
            {
                var motion = Marshal.PtrToStructure<XcbInputEvent>(eventPtr);
                InputQueue.Enqueue(new MouseMovedEvent(motion.event_x, motion.event_y));
                break;
            }

            case XcbConstants.XCB_LEAVE_NOTIFY:
                if (!WindowEventDecode.IsGrab(Marshal.PtrToStructure<XcbLeaveEvent>(eventPtr).mode))
                {
                    InputQueue.Enqueue(new PointerLeftEvent());
                }
                break;

            case XcbConstants.XCB_FOCUS_IN:
            case XcbConstants.XCB_FOCUS_OUT:
            {
                var focus = Marshal.PtrToStructure<XcbFocusEvent>(eventPtr);
                if (WindowEventDecode.IsFocusOfWindow(focus.mode, focus.detail))
                {
                    InputQueue.Enqueue(new WindowFocusEvent(type == XcbConstants.XCB_FOCUS_IN));
                }
                break;
            }

            default:
                // X sends some events that were not asked for.
                break;
        }
    }

    private void DispatchKey(IntPtr eventPtr, bool pressed)
    {
        var keyEvent = Marshal.PtrToStructure<XcbInputEvent>(eventPtr);
        bool wasDown = _down[keyEvent.detail];
        _down[keyEvent.detail] = pressed;

        Key key = KeyAt(keyEvent.detail);
        if (key == Key.Unknown)
        {
            return;
        }

        if (!pressed)
        {
            InputQueue.Enqueue(new KeyReleasedEvent(key));
            return;
        }

        KeyModifiers held = WindowEventDecode.ModifiersOfXState(keyEvent.state);
        InputQueue.Enqueue(new KeyPressedEvent(key, WindowEventDecode.Beside(key, held), Repeat: wasDown));
    }

    private void DispatchButton(IntPtr eventPtr, bool pressed)
    {
        var button = Marshal.PtrToStructure<XcbInputEvent>(eventPtr);
        int x = button.event_x;
        int y = button.event_y;
        switch (button.detail)
        {
            // X11 calls the middle button 2 and the right one 3.
            case XcbConstants.XCB_BUTTON_LEFT:
                InputQueue.Enqueue(new MouseButtonEvent(MouseButton.Left, pressed, x, y));
                break;
            case XcbConstants.XCB_BUTTON_MIDDLE:
                InputQueue.Enqueue(new MouseButtonEvent(MouseButton.Middle, pressed, x, y));
                break;
            case XcbConstants.XCB_BUTTON_RIGHT:
                InputQueue.Enqueue(new MouseButtonEvent(MouseButton.Right, pressed, x, y));
                break;
            // A notch of the wheel comes as a press and a release; only the press counts.
            case XcbConstants.XCB_BUTTON_WHEEL_UP:
                if (pressed)
                {
                    InputQueue.Enqueue(new MouseWheelEvent(1, x, y));
                }
                break;
            case XcbConstants.XCB_BUTTON_WHEEL_DOWN:
                if (pressed)
                {
                    InputQueue.Enqueue(new MouseWheelEvent(-1, x, y));
                }
                break;
            default:
                break;
        }
    }

    /// <summary>The key with this X11 key code.</summary>
    internal Key KeyAt(byte keycode) => _keys[keycode];

    /// <exception cref="CannotStartException">The driver makes no surface for the window.</exception>
    public IntPtr CreateVulkanSurface(IntPtr instanceHandle)
    {
        if (instanceHandle == IntPtr.Zero)
        {
            throw new ArgumentException("VkInstance handle must be non-zero.", nameof(instanceHandle));
        }
        if (_connection == IntPtr.Zero || _window == 0)
        {
            throw new InvalidOperationException(
                "Cannot create a Vulkan surface for a window that is not open.");
        }

        var createInfo = new VkXcbSurfaceCreateInfoKHR
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_XCB_SURFACE_CREATE_INFO_KHR,
            pNext = IntPtr.Zero,
            flags = 0,
            connection = _connection,
            window = _window,
        };

        VkResult result = VkApi.vkCreateXcbSurfaceKHR(
            instanceHandle, in createInfo, IntPtr.Zero, out IntPtr surface);
        RequireSurface(result);
        return surface;
    }

    internal static void RequireSurface(VkResult result)
    {
        if (result != VkResult.VK_SUCCESS)
        {
            throw new CannotStartException(
                $"the graphics driver cannot draw into a window of this display (vkCreateXcbSurfaceKHR failed: {result})",
                "update the graphics driver, or start the game on the display the graphics card drives");
        }
    }

    public void Dispose()
    {
        if (_window != 0 && _connection != IntPtr.Zero)
        {
            XcbApi.xcb_destroy_window(_connection, _window);
            XcbApi.xcb_flush(_connection);
            _window = 0;
        }
        if (_connection != IntPtr.Zero)
        {
            XcbApi.xcb_disconnect(_connection);
            _connection = IntPtr.Zero;
        }
        _isOpen = false;
    }
}
