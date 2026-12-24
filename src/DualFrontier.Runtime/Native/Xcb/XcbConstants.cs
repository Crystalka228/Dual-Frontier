namespace DualFrontier.Runtime.Native.Xcb;

/// <summary>
/// Numbers of the X11 protocol that the XCB window needs. The wire format fixes them, not the version of a
/// library.
/// </summary>
internal static class XcbConstants
{
    // The kind of an event, in its first byte. The high bit marks an event that a client sent.
    internal const byte XCB_RESPONSE_TYPE_MASK = 0x7F;

    internal const byte XCB_KEY_PRESS = 2;
    internal const byte XCB_KEY_RELEASE = 3;
    internal const byte XCB_BUTTON_PRESS = 4;
    internal const byte XCB_BUTTON_RELEASE = 5;
    internal const byte XCB_MOTION_NOTIFY = 6;
    internal const byte XCB_LEAVE_NOTIFY = 8;
    internal const byte XCB_FOCUS_IN = 9;
    internal const byte XCB_FOCUS_OUT = 10;
    internal const byte XCB_KEYMAP_NOTIFY = 11;
    internal const byte XCB_CONFIGURE_NOTIFY = 22;
    internal const byte XCB_CLIENT_MESSAGE = 33;

    // Why the focus or the pointer changed windows, and from where.
    internal const byte XCB_NOTIFY_MODE_GRAB = 1;
    internal const byte XCB_NOTIFY_MODE_UNGRAB = 2;
    internal const byte XCB_NOTIFY_DETAIL_POINTER = 5;

    // The modifiers in the state of an event.
    internal const ushort XCB_MOD_MASK_SHIFT = 0x0001;
    internal const ushort XCB_MOD_MASK_CONTROL = 0x0004;
    internal const ushort XCB_MOD_MASK_1 = 0x0008;

    // The button of an event stands in its detail. A notch of the wheel is a button too.
    internal const byte XCB_BUTTON_LEFT = 1;
    internal const byte XCB_BUTTON_MIDDLE = 2;
    internal const byte XCB_BUTTON_RIGHT = 3;
    internal const byte XCB_BUTTON_WHEEL_UP = 4;
    internal const byte XCB_BUTTON_WHEEL_DOWN = 5;

    // Which values follow xcb_create_window. They stand in the order of the bits, the lowest first.
    internal const uint XCB_CW_BACK_PIXEL = 0x00000002;
    internal const uint XCB_CW_EVENT_MASK = 0x00000800;

    // Which events a window asks for.
    internal const uint XCB_EVENT_MASK_KEY_PRESS = 0x00000001;
    internal const uint XCB_EVENT_MASK_KEY_RELEASE = 0x00000002;
    internal const uint XCB_EVENT_MASK_BUTTON_PRESS = 0x00000004;
    internal const uint XCB_EVENT_MASK_BUTTON_RELEASE = 0x00000008;
    internal const uint XCB_EVENT_MASK_LEAVE_WINDOW = 0x00000020;
    internal const uint XCB_EVENT_MASK_POINTER_MOTION = 0x00000040;
    internal const uint XCB_EVENT_MASK_KEYMAP_STATE = 0x00004000;
    internal const uint XCB_EVENT_MASK_STRUCTURE_NOTIFY = 0x00020000;
    internal const uint XCB_EVENT_MASK_FOCUS_CHANGE = 0x00200000;

    internal const ushort XCB_WINDOW_CLASS_INPUT_OUTPUT = 1;
    internal const byte XCB_COPY_FROM_PARENT = 0;

    // Which values follow xcb_configure_window.
    internal const ushort XCB_CONFIG_WINDOW_WIDTH = 0x0004;
    internal const ushort XCB_CONFIG_WINDOW_HEIGHT = 0x0008;

    internal const byte XCB_PROP_MODE_REPLACE = 0;

    // Atoms that the protocol itself numbers.
    internal const uint XCB_ATOM_NONE = 0;
    internal const uint XCB_ATOM_ATOM = 4;
    internal const uint XCB_ATOM_STRING = 31;
    internal const uint XCB_ATOM_WM_NAME = 39;
}
