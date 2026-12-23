using System.Runtime.InteropServices;
using DualFrontier.Runtime.Input;
using DualFrontier.Runtime.Native.Vulkan;
using DualFrontier.Runtime.Native.Win32;

namespace DualFrontier.Runtime.Window;

/// <summary>
/// The window on Windows. It owns the window class, the window and the delegate that Windows calls, and every
/// call belongs to the thread that created it.
/// </summary>
public sealed class Win32Window : IWindow
{
    private readonly WindowOptions _options;
    private IntPtr _hwnd;
    private IntPtr _hinstance;
    private string _className = string.Empty;
    private bool _isOpen;
    private GCHandle _wndProcHandle;
    private WindowProc? _wndProc;
    private int _currentWidth;
    private int _currentHeight;

    // Windows tells of the pointer leaving once for each time it is asked.
    private bool _pointerIsWatched;
    private int _wheelRest;

    public int Width => _currentWidth;
    public int Height => _currentHeight;
    public bool IsOpen => _isOpen;

    internal InputEventQueue InputQueue { get; }

    public Win32Window(WindowOptions options, InputEventQueue inputQueue)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(inputQueue);

        _options = options;
        _currentWidth = options.Width;
        _currentHeight = options.Height;
        InputQueue = inputQueue;
        InitializeWin32();
    }

    private void InitializeWin32()
    {
        _hinstance = Win32Api.GetModuleHandle(null);
        if (_hinstance == IntPtr.Zero)
        {
            throw new InvalidOperationException(
                $"GetModuleHandle failed: Win32 error {Win32Api.GetLastError()}");
        }

        _className = $"DualFrontierWindow_{Guid.NewGuid():N}";

        // Windows holds only the function pointer, which does not keep the delegate alive.
        _wndProc = WindowProcedure;
        _wndProcHandle = GCHandle.Alloc(_wndProc);

        // Nobody can dispose an object whose constructor threw, so it rolls back itself.
        try
        {
            var wndClass = new WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                style = Win32Constants.CS_OWNDC | Win32Constants.CS_HREDRAW | Win32Constants.CS_VREDRAW,
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                cbClsExtra = 0,
                cbWndExtra = 0,
                hInstance = _hinstance,
                hIcon = Win32Api.LoadIcon(IntPtr.Zero, Win32Constants.IDI_APPLICATION),
                hCursor = Win32Api.LoadCursor(IntPtr.Zero, Win32Constants.IDC_ARROW),
                hbrBackground = IntPtr.Zero,
                lpszMenuName = null,
                lpszClassName = _className,
                hIconSm = IntPtr.Zero,
            };

            if (Win32Api.RegisterClassEx(in wndClass) == 0)
            {
                throw new InvalidOperationException(
                    $"RegisterClassEx failed: Win32 error {Win32Api.GetLastError()}");
            }

            _hwnd = Win32Api.CreateWindowEx(
                dwExStyle: 0,
                lpClassName: _className,
                lpWindowName: _options.Title,
                dwStyle: Win32Constants.WS_OVERLAPPEDWINDOW,
                X: Win32Constants.CW_USEDEFAULT,
                Y: Win32Constants.CW_USEDEFAULT,
                nWidth: _options.Width,
                nHeight: _options.Height,
                hWndParent: IntPtr.Zero,
                hMenu: IntPtr.Zero,
                hInstance: _hinstance,
                lpParam: IntPtr.Zero);

            if (_hwnd == IntPtr.Zero)
            {
                throw new InvalidOperationException(
                    $"CreateWindowEx failed: Win32 error {Win32Api.GetLastError()}");
            }

            _isOpen = true;
        }
        catch
        {
            RollbackWin32Initialization();
            throw;
        }
    }

    /// <summary>What <see cref="Dispose"/> does, for a constructor that fails.</summary>
    private void RollbackWin32Initialization()
    {
        if (_hwnd != IntPtr.Zero)
        {
            Win32Api.DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }
        if (!string.IsNullOrEmpty(_className) && _hinstance != IntPtr.Zero)
        {
            Win32Api.UnregisterClass(_className, _hinstance);
            _className = string.Empty;
        }
        if (_wndProcHandle.IsAllocated)
        {
            _wndProcHandle.Free();
        }
        _wndProc = null;
        _isOpen = false;
    }

    private IntPtr WindowProcedure(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case Win32Constants.WM_CLOSE:
                _isOpen = false;
                Win32Api.DestroyWindow(hWnd);
                return IntPtr.Zero;
            case Win32Constants.WM_DESTROY:
                Win32Api.PostQuitMessage(0);
                _isOpen = false;
                return IntPtr.Zero;
            case Win32Constants.WM_SIZE:
                WindowEventDecode.UnpackSizeLParam(
                    lParam.ToInt64(), out int reportedWidth, out int reportedHeight);
                if (WindowEventDecode.TrySize(
                        reportedWidth, reportedHeight, _currentWidth, _currentHeight,
                        out int newWidth, out int newHeight))
                {
                    _currentWidth = newWidth;
                    _currentHeight = newHeight;
                    InputQueue.Enqueue(new WindowResizeEvent(newWidth, newHeight));
                }
                return Win32Api.DefWindowProc(hWnd, msg, wParam, lParam);

            case Win32Constants.WM_KEYDOWN:
                PublishKey(wParam, lParam, pressed: true);
                return IntPtr.Zero;
            case Win32Constants.WM_KEYUP:
                PublishKey(wParam, lParam, pressed: false);
                return IntPtr.Zero;

            // The keys with Alt, and F10.
            case Win32Constants.WM_SYSKEYDOWN:
            case Win32Constants.WM_SYSKEYUP:
                PublishKey(wParam, lParam, pressed: msg == Win32Constants.WM_SYSKEYDOWN);
                return WindowEventDecode.GoesOnToWindows((int)wParam.ToInt64())
                    ? Win32Api.DefWindowProc(hWnd, msg, wParam, lParam)
                    : IntPtr.Zero;

            case Win32Constants.WM_MOUSEMOVE:
            {
                WatchPointer(hWnd);
                WindowEventDecode.UnpackPositionLParam(lParam.ToInt64(), out int x, out int y);
                InputQueue.Enqueue(new MouseMovedEvent(x, y));
                return IntPtr.Zero;
            }
            case Win32Constants.WM_MOUSELEAVE:
                _pointerIsWatched = false;
                InputQueue.Enqueue(new PointerLeftEvent());
                return IntPtr.Zero;
            case Win32Constants.WM_LBUTTONDOWN:
                return PublishButton(MouseButton.Left, pressed: true, lParam);
            case Win32Constants.WM_LBUTTONUP:
                return PublishButton(MouseButton.Left, pressed: false, lParam);
            case Win32Constants.WM_RBUTTONDOWN:
                return PublishButton(MouseButton.Right, pressed: true, lParam);
            case Win32Constants.WM_RBUTTONUP:
                return PublishButton(MouseButton.Right, pressed: false, lParam);
            case Win32Constants.WM_MBUTTONDOWN:
                return PublishButton(MouseButton.Middle, pressed: true, lParam);
            case Win32Constants.WM_MBUTTONUP:
                return PublishButton(MouseButton.Middle, pressed: false, lParam);
            case Win32Constants.WM_MOUSEWHEEL:
            {
                int notches = WindowEventDecode.TakeNotches((short)((wParam.ToInt64() >> 16) & 0xFFFF), ref _wheelRest);
                if (notches != 0)
                {
                    // The only mouse message whose position is that of the screen.
                    WindowEventDecode.UnpackPositionLParam(lParam.ToInt64(), out int x, out int y);
                    var position = new POINT { x = x, y = y };
                    Win32Api.ScreenToClient(hWnd, ref position);
                    InputQueue.Enqueue(new MouseWheelEvent(notches, position.x, position.y));
                }
                return IntPtr.Zero;
            }

            case Win32Constants.WM_SETFOCUS:
                InputQueue.Enqueue(new WindowFocusEvent(Focused: true));
                return IntPtr.Zero;
            case Win32Constants.WM_KILLFOCUS:
                InputQueue.Enqueue(new WindowFocusEvent(Focused: false));
                return IntPtr.Zero;

            default:
                return Win32Api.DefWindowProc(hWnd, msg, wParam, lParam);
        }
    }

    private void PublishKey(IntPtr wParam, IntPtr lParam, bool pressed)
    {
        WindowEventDecode.UnpackKeyLParam(lParam.ToInt64(), out int scanCode, out bool extended, out bool wasDown);
        if (scanCode == 0)
        {
            // Another program sent the message by the virtual key alone.
            uint found = Win32Api.MapVirtualKey((uint)wParam.ToInt64(), Win32Constants.MAPVK_VK_TO_VSC_EX);
            scanCode = (int)(found & 0xFF);
            extended = (found >> 8) == Win32Constants.EXTENDED_SCAN_CODE_PREFIX;
        }

        Key key = ScanCodeMapper.Map(scanCode, extended);
        if (key == Key.Unknown)
        {
            return;
        }

        InputQueue.Enqueue(pressed
            ? new KeyPressedEvent(key, WindowEventDecode.Beside(key, HeldModifiers()), Repeat: wasDown)
            : new KeyReleasedEvent(key));
    }

    /// <summary>The modifiers as they were when the message in hand was made, not as they are now.</summary>
    private static KeyModifiers HeldModifiers()
        => (IsDown(Win32Constants.VK_SHIFT) ? KeyModifiers.Shift : KeyModifiers.None)
            | (IsDown(Win32Constants.VK_CONTROL) ? KeyModifiers.Control : KeyModifiers.None)
            | (IsDown(Win32Constants.VK_MENU) ? KeyModifiers.Alt : KeyModifiers.None);

    // The highest bit says it, which makes the number negative.
    private static bool IsDown(int virtualKey) => Win32Api.GetKeyState(virtualKey) < 0;

    private IntPtr PublishButton(MouseButton button, bool pressed, IntPtr lParam)
    {
        WindowEventDecode.UnpackPositionLParam(lParam.ToInt64(), out int x, out int y);
        InputQueue.Enqueue(new MouseButtonEvent(button, pressed, x, y));
        return IntPtr.Zero;
    }

    private void WatchPointer(IntPtr hWnd)
    {
        if (_pointerIsWatched)
        {
            return;
        }

        var ask = new TRACKMOUSEEVENT
        {
            cbSize = (uint)Marshal.SizeOf<TRACKMOUSEEVENT>(),
            dwFlags = Win32Constants.TME_LEAVE,
            hwndTrack = hWnd,
            dwHoverTime = 0,
        };
        _pointerIsWatched = Win32Api.TrackMouseEvent(ref ask);
    }

    public IntPtr CreateVulkanSurface(IntPtr instanceHandle)
    {
        if (instanceHandle == IntPtr.Zero)
        {
            throw new ArgumentException("VkInstance handle must be non-zero.", nameof(instanceHandle));
        }
        if (_hwnd == IntPtr.Zero)
        {
            throw new InvalidOperationException(
                "Cannot create a Vulkan surface for a window that is not open.");
        }

        IntPtr hinstance = Win32Api.GetModuleHandle(null);
        if (hinstance == IntPtr.Zero)
        {
            throw new InvalidOperationException(
                $"GetModuleHandle (Win32 surface foundation) failed: error {Win32Api.GetLastError()}");
        }

        var createInfo = new VkWin32SurfaceCreateInfoKHR
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_WIN32_SURFACE_CREATE_INFO_KHR,
            pNext = IntPtr.Zero,
            flags = 0,
            hinstance = hinstance,
            hwnd = _hwnd,
        };

        VkResult result = VkApi.vkCreateWin32SurfaceKHR(
            instanceHandle, in createInfo, IntPtr.Zero, out IntPtr surface);
        if (result != VkResult.VK_SUCCESS)
        {
            throw new InvalidOperationException(
                $"vkCreateWin32SurfaceKHR failed: {result}. Verify VK_KHR_win32_surface instance " +
                "extension was activated by VulkanInstance (it selects the surface extension by " +
                "platform).");
        }

        return surface;
    }

    public void Show() => Win32Api.ShowWindow(_hwnd, Win32Constants.SW_SHOW);

    public void Hide() => Win32Api.ShowWindow(_hwnd, Win32Constants.SW_HIDE);

    public void PumpMessages()
    {
        while (Win32Api.PeekMessage(out MSG msg, IntPtr.Zero, 0, 0, Win32Constants.PM_REMOVE))
        {
            if (msg.message == Win32Constants.WM_QUIT)
            {
                _isOpen = false;
                break;
            }
            Win32Api.TranslateMessage(in msg);
            Win32Api.DispatchMessage(in msg);
        }
    }

    public void Dispose()
    {
        if (_hwnd != IntPtr.Zero)
        {
            Win32Api.DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }
        if (!string.IsNullOrEmpty(_className) && _hinstance != IntPtr.Zero)
        {
            Win32Api.UnregisterClass(_className, _hinstance);
            _className = string.Empty;
        }
        if (_wndProcHandle.IsAllocated)
        {
            _wndProcHandle.Free();
        }
        _wndProc = null;
        _isOpen = false;
    }
}
