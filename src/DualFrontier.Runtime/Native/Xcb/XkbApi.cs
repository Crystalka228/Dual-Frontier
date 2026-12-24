using System.Runtime.InteropServices;

namespace DualFrontier.Runtime.Native.Xcb;

/// <summary>
/// The parts of libxkbcommon and libxkbcommon-x11 that tell the place of a key on the keyboard from its X11 key
/// code, and the one request of the XKB extension that a window needs itself.
/// </summary>
internal static partial class XkbApi
{
    internal const string XkbLib = "libxkbcommon.so.0";
    internal const string XkbX11Lib = "libxkbcommon-x11.so.0";

    // libxkbcommon-x11 is linked against it, so it is there whenever that one loads.
    private const string XcbXkbLib = "libxcb-xkb.so.1";

    internal const int XKB_CONTEXT_NO_FLAGS = 0;
    internal const int XKB_KEYMAP_COMPILE_NO_FLAGS = 0;
    internal const int XKB_X11_SETUP_XKB_EXTENSION_NO_FLAGS = 0;

    /// <summary>Minimum XKB protocol version libxkbcommon-x11 requires of the server.</summary>
    internal const ushort XKB_X11_MIN_MAJOR_XKB_VERSION = 1;
    internal const ushort XKB_X11_MIN_MINOR_XKB_VERSION = 0;

    /// <summary>Returned by <see cref="xkb_x11_get_core_keyboard_device_id"/> on failure.</summary>
    internal const int XKB_INVALID_DEVICE_ID = -1;

    /// <summary>The device number that stands for the keyboard of the display.</summary>
    internal const ushort XCB_XKB_ID_USE_CORE_KBD = 0x0100;

    /// <summary>
    /// Makes a held key arrive as presses alone, with one release at the end. Without it the server sends a
    /// release before every repeat.
    /// </summary>
    internal const uint XCB_XKB_PER_CLIENT_FLAG_DETECTABLE_AUTO_REPEAT = 1;

    [LibraryImport(XkbLib, EntryPoint = "xkb_context_new")]
    internal static partial IntPtr xkb_context_new(int flags);

    [LibraryImport(XkbLib, EntryPoint = "xkb_context_unref")]
    internal static partial void xkb_context_unref(IntPtr context);

    [LibraryImport(XkbLib, EntryPoint = "xkb_keymap_unref")]
    internal static partial void xkb_keymap_unref(IntPtr keymap);

    /// <summary>
    /// The name of the place of a key, as ASCII. It belongs to the keymap and is not released; zero for a key
    /// code without a name.
    /// </summary>
    [LibraryImport(XkbLib, EntryPoint = "xkb_keymap_key_get_name")]
    internal static partial IntPtr xkb_keymap_key_get_name(IntPtr keymap, uint key);

    /// <summary>Negotiates the XKB extension on the connection. Non-zero on success.</summary>
    [LibraryImport(XkbX11Lib, EntryPoint = "xkb_x11_setup_xkb_extension")]
    internal static partial int xkb_x11_setup_xkb_extension(
        IntPtr connection,
        ushort major_xkb_version,
        ushort minor_xkb_version,
        int flags,
        IntPtr major_xkb_version_out,
        IntPtr minor_xkb_version_out,
        IntPtr base_event_out,
        IntPtr base_error_out);

    [LibraryImport(XkbX11Lib, EntryPoint = "xkb_x11_get_core_keyboard_device_id")]
    internal static partial int xkb_x11_get_core_keyboard_device_id(IntPtr connection);

    [LibraryImport(XkbX11Lib, EntryPoint = "xkb_x11_keymap_new_from_device")]
    internal static partial IntPtr xkb_x11_keymap_new_from_device(
        IntPtr context, IntPtr connection, int device_id, int flags);

    [LibraryImport(XcbXkbLib, EntryPoint = "xcb_xkb_per_client_flags")]
    internal static partial XcbXkbPerClientFlagsCookie xcb_xkb_per_client_flags(
        IntPtr connection,
        ushort deviceSpec,
        uint change,
        uint value,
        uint ctrlsToChange,
        uint autoCtrls,
        uint autoCtrlsValues);

    /// <summary>Waits for the reply. The caller releases it with <see cref="XcbApi.free"/>.</summary>
    [LibraryImport(XcbXkbLib, EntryPoint = "xcb_xkb_per_client_flags_reply")]
    internal static partial IntPtr xcb_xkb_per_client_flags_reply(
        IntPtr connection, XcbXkbPerClientFlagsCookie cookie, IntPtr error);
}
