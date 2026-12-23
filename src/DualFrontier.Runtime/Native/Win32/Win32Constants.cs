namespace DualFrontier.Runtime.Native.Win32;

internal static class Win32Constants
{
    // Window messages.
    internal const uint WM_DESTROY = 0x0002;
    internal const uint WM_SIZE = 0x0005;
    internal const uint WM_SETFOCUS = 0x0007;
    internal const uint WM_KILLFOCUS = 0x0008;
    internal const uint WM_CLOSE = 0x0010;
    internal const uint WM_QUIT = 0x0012;
    internal const uint WM_KEYDOWN = 0x0100;
    internal const uint WM_KEYUP = 0x0101;
    internal const uint WM_SYSKEYDOWN = 0x0104;
    internal const uint WM_SYSKEYUP = 0x0105;
    internal const uint WM_MOUSEMOVE = 0x0200;
    internal const uint WM_LBUTTONDOWN = 0x0201;
    internal const uint WM_LBUTTONUP = 0x0202;
    internal const uint WM_RBUTTONDOWN = 0x0204;
    internal const uint WM_RBUTTONUP = 0x0205;
    internal const uint WM_MBUTTONDOWN = 0x0207;
    internal const uint WM_MBUTTONUP = 0x0208;
    internal const uint WM_MOUSEWHEEL = 0x020A;
    internal const uint WM_MOUSELEAVE = 0x02A3;

    // Virtual key codes, for what a scan code cannot say: whether a modifier is held on either side, and
    // which system key Windows itself would act on.
    internal const int VK_SHIFT = 0x10;
    internal const int VK_CONTROL = 0x11;
    internal const int VK_MENU = 0x12;  // Alt
    internal const int VK_F10 = 0x79;

    // MapVirtualKey: from a virtual key to a scan code, with the prefix of an extended one in the second byte.
    internal const uint MAPVK_VK_TO_VSC_EX = 4;
    internal const uint EXTENDED_SCAN_CODE_PREFIX = 0xE0;

    // TrackMouseEvent: one WM_MOUSELEAVE when the pointer leaves the window.
    internal const uint TME_LEAVE = 0x00000002;

    // One notch of the wheel.
    internal const int WHEEL_DELTA = 120;

    // Window styles
    internal const uint WS_OVERLAPPEDWINDOW = 0x00CF0000;
    internal const uint WS_VISIBLE = 0x10000000;

    // Class styles
    internal const uint CS_OWNDC = 0x0020;
    internal const uint CS_HREDRAW = 0x0002;
    internal const uint CS_VREDRAW = 0x0001;

    // Cursor + icon defaults (MAKEINTRESOURCE values)
    internal const int IDC_ARROW = 32512;
    internal const int IDI_APPLICATION = 32512;

    // ShowWindow nCmdShow values
    internal const int SW_HIDE = 0;
    internal const int SW_SHOW = 5;

    // PeekMessage flags
    internal const uint PM_NOREMOVE = 0x0000;
    internal const uint PM_REMOVE = 0x0001;

    // CreateWindowEx default position/size — CW_USEDEFAULT
    internal const int CW_USEDEFAULT = unchecked((int)0x80000000);
}
