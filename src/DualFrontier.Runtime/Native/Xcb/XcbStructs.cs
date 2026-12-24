using System.Runtime.InteropServices;

namespace DualFrontier.Runtime.Native.Xcb;

// The X11 protocol fixes every layout below, so the offsets are the same in every version of libxcb. An event
// comes in a buffer of 32 bytes; a shorter struct leaves the rest unread.

/// <summary>
/// xcb_screen_t (40 bytes). Few of the fields are read; the others keep those in their place.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct XcbScreen
{
    internal uint root;
    internal uint default_colormap;
    internal uint white_pixel;
    internal uint black_pixel;
    internal uint current_input_masks;
    internal ushort width_in_pixels;
    internal ushort height_in_pixels;
    internal ushort width_in_millimeters;
    internal ushort height_in_millimeters;
    internal ushort min_installed_maps;
    internal ushort max_installed_maps;
    internal uint root_visual;
    internal byte backing_stores;
    internal byte save_unders;
    internal byte root_depth;
    internal byte allowed_depths_len;
}

/// <summary>xcb_screen_iterator_t (16 bytes).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct XcbScreenIterator
{
    internal IntPtr data;
    internal int rem;
    internal int index;
}

/// <summary>xcb_intern_atom_cookie_t, the number of the request.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct XcbInternAtomCookie
{
    internal uint sequence;
}

/// <summary>xcb_void_cookie_t. Distinct type from the atom cookie so the two cannot be swapped.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct XcbVoidCookie
{
    internal uint sequence;
}

/// <summary>xcb_intern_atom_reply_t (12 bytes). Caller frees the reply.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct XcbInternAtomReply
{
    internal byte response_type;
    internal byte pad0;
    internal ushort sequence;
    internal uint length;
    internal uint atom;
}

/// <summary>xcb_generic_event_t (32 bytes, and the full number of the request that libxcb adds).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct XcbGenericEvent
{
    internal byte response_type;
    internal byte pad0;
    internal ushort sequence;
    internal uint pad1;
    internal uint pad2;
    internal uint pad3;
    internal uint pad4;
    internal uint pad5;
    internal uint pad6;
    internal uint pad7;
    internal uint full_sequence;
}

/// <summary>xcb_configure_notify_event_t (28 bytes).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct XcbConfigureNotifyEvent
{
    internal byte response_type;
    internal byte pad0;
    internal ushort sequence;
    internal uint @event;
    internal uint window;
    internal uint above_sibling;
    internal short x;
    internal short y;
    internal ushort width;
    internal ushort height;
    internal ushort border_width;
    internal byte override_redirect;
    internal byte pad1;
}

/// <summary>
/// xcb_client_message_event_t (32 bytes). Its data is a union of 20 bytes; a message of WM_PROTOCOLS has the
/// atom of the protocol in the first word.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct XcbClientMessageEvent
{
    internal byte response_type;
    internal byte format;
    internal ushort sequence;
    internal uint window;
    internal uint type;
    internal uint data0;
    internal uint data1;
    internal uint data2;
    internal uint data3;
    internal uint data4;
}

/// <summary>
/// xcb_key_press_event_t (32 bytes). The events of a key release, of a button and of a motion have the same
/// layout, and <c>detail</c> is the key code or the button.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct XcbInputEvent
{
    internal byte response_type;
    internal byte detail;
    internal ushort sequence;
    internal uint time;
    internal uint root;
    internal uint @event;
    internal uint child;
    internal short root_x;
    internal short root_y;
    internal short event_x;
    internal short event_y;
    internal ushort state;
    internal byte same_screen;
    internal byte pad0;
}

/// <summary>xcb_focus_in_event_t / xcb_focus_out_event_t (12 bytes).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct XcbFocusEvent
{
    internal byte response_type;
    internal byte detail;
    internal ushort sequence;
    internal uint @event;
    internal byte mode;
    internal byte pad0;
    internal byte pad1;
    internal byte pad2;
}

/// <summary>xcb_leave_notify_event_t (32 bytes).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct XcbLeaveEvent
{
    internal byte response_type;
    internal byte detail;
    internal ushort sequence;
    internal uint time;
    internal uint root;
    internal uint @event;
    internal uint child;
    internal short root_x;
    internal short root_y;
    internal short event_x;
    internal short event_y;
    internal ushort state;
    internal byte mode;
    internal byte same_screen_focus;
}

/// <summary>xcb_xkb_per_client_flags_cookie_t.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct XcbXkbPerClientFlagsCookie
{
    internal uint sequence;
}
