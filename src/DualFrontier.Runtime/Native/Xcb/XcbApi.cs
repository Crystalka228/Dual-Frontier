using System.Runtime.InteropServices;

namespace DualFrontier.Runtime.Native.Xcb;

/// <summary>
/// The part of libxcb that the XCB window needs. <c>libxcb-icccm</c> and <c>libxcb-keysyms</c> are left out
/// on purpose, because each would be one more library to install: atoms cover the close protocol, and
/// <see cref="XkbApi"/> translates keys. A connection is used on the thread that made it.
/// </summary>
internal static partial class XcbApi
{
    internal const string XcbLib = "libxcb.so.1";

    // For free: the events and replies of libxcb are allocated with malloc.
    private const string LibC = "libc.so.6";

    [LibraryImport(XcbLib, EntryPoint = "xcb_connect", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial IntPtr xcb_connect(string? displayname, out int screenp);

    [LibraryImport(XcbLib, EntryPoint = "xcb_disconnect")]
    internal static partial void xcb_disconnect(IntPtr connection);

    /// <summary>Non-zero once the connection is in an unrecoverable error state.</summary>
    [LibraryImport(XcbLib, EntryPoint = "xcb_connection_has_error")]
    internal static partial int xcb_connection_has_error(IntPtr connection);

    [LibraryImport(XcbLib, EntryPoint = "xcb_flush")]
    internal static partial int xcb_flush(IntPtr connection);

    [LibraryImport(XcbLib, EntryPoint = "xcb_get_setup")]
    internal static partial IntPtr xcb_get_setup(IntPtr connection);

    [LibraryImport(XcbLib, EntryPoint = "xcb_setup_roots_iterator")]
    internal static partial XcbScreenIterator xcb_setup_roots_iterator(IntPtr setup);

    [LibraryImport(XcbLib, EntryPoint = "xcb_screen_next")]
    internal static partial void xcb_screen_next(ref XcbScreenIterator iterator);

    [LibraryImport(XcbLib, EntryPoint = "xcb_generate_id")]
    internal static partial uint xcb_generate_id(IntPtr connection);

    [LibraryImport(XcbLib, EntryPoint = "xcb_create_window")]
    internal static partial XcbVoidCookie xcb_create_window(
        IntPtr connection,
        byte depth,
        uint wid,
        uint parent,
        short x,
        short y,
        ushort width,
        ushort height,
        ushort border_width,
        ushort @class,
        uint visual,
        uint value_mask,
        ref uint value_list);

    [LibraryImport(XcbLib, EntryPoint = "xcb_map_window")]
    internal static partial XcbVoidCookie xcb_map_window(IntPtr connection, uint window);

    [LibraryImport(XcbLib, EntryPoint = "xcb_unmap_window")]
    internal static partial XcbVoidCookie xcb_unmap_window(IntPtr connection, uint window);

    [LibraryImport(XcbLib, EntryPoint = "xcb_destroy_window")]
    internal static partial XcbVoidCookie xcb_destroy_window(IntPtr connection, uint window);

    [LibraryImport(XcbLib, EntryPoint = "xcb_configure_window")]
    internal static partial XcbVoidCookie xcb_configure_window(
        IntPtr connection, uint window, ushort value_mask, ref uint value_list);

    [LibraryImport(XcbLib, EntryPoint = "xcb_intern_atom", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial XcbInternAtomCookie xcb_intern_atom(
        IntPtr connection,
        [MarshalAs(UnmanagedType.U1)] bool only_if_exists,
        ushort name_len,
        string name);

    /// <summary>Waits for the reply. The caller releases it with <see cref="free"/>.</summary>
    [LibraryImport(XcbLib, EntryPoint = "xcb_intern_atom_reply")]
    internal static partial IntPtr xcb_intern_atom_reply(
        IntPtr connection, XcbInternAtomCookie cookie, IntPtr error);

    [LibraryImport(XcbLib, EntryPoint = "xcb_change_property")]
    internal static partial XcbVoidCookie xcb_change_property(
        IntPtr connection,
        byte mode,
        uint window,
        uint property,
        uint type,
        byte format,
        uint data_len,
        IntPtr data);

    /// <summary>
    /// Does not wait: zero means that no event is queued. The caller releases an event with
    /// <see cref="free"/>.
    /// </summary>
    [LibraryImport(XcbLib, EntryPoint = "xcb_poll_for_event")]
    internal static partial IntPtr xcb_poll_for_event(IntPtr connection);

    [LibraryImport(XcbLib, EntryPoint = "xcb_send_event")]
    internal static partial XcbVoidCookie xcb_send_event(
        IntPtr connection,
        [MarshalAs(UnmanagedType.U1)] bool propagate,
        uint destination,
        uint event_mask,
        IntPtr @event);

    [LibraryImport(LibC, EntryPoint = "free")]
    internal static partial void free(IntPtr ptr);
}
