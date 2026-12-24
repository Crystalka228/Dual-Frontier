using System;
using System.Runtime.InteropServices;

namespace DualFrontier.Distribution.Tests.Published;

/// <summary>
/// The window of the game on a virtual display: what a player sees in it, and its end as a player ends it, by
/// the message that a window manager sends. No window manager runs there, so the test sends it.
/// </summary>
internal static class GameWindow
{
    private const string Xcb = "libxcb.so.1";
    private const byte ClientMessage = 33;
    private const byte ZPixmap = 2;
    private const uint NoWindow = 0;

    // The size the game opens its window with.
    private const ushort Width = 1280;
    private const ushort Height = 720;

    /// <summary>
    /// The pixels of the window, four bytes each and row by row; empty as long as there is no window that shows
    /// something. Asked of the display and not of the game, so it works for a build without the bridge.
    /// </summary>
    public static byte[] Look(string display) => WithTheWindow(display, (connection, window) =>
    {
        IntPtr image = xcb_get_image_reply(
            connection,
            xcb_get_image(connection, ZPixmap, window, 0, 0, Width, Height, planes: uint.MaxValue),
            IntPtr.Zero);
        // The display refuses while the window is not shown yet.
        if (image == IntPtr.Zero)
            return [];
        var pixels = new byte[xcb_get_image_data_length(image)];
        Marshal.Copy(xcb_get_image_data(image), pixels, 0, pixels.Length);
        free(image);
        return pixels;
    }) ?? [];

    /// <summary>
    /// Gives the window the focus, or takes it away, as a window manager does when the player goes to another
    /// program; false as long as there is no window that is shown.
    /// </summary>
    public static bool Focus(string display, bool focused) => WithTheWindow(display, (connection, window) =>
    {
        xcb_set_input_focus(connection, revertTo: 0, focused ? window : NoWindow, time: 0);
        IntPtr reply = xcb_get_input_focus_reply(connection, xcb_get_input_focus(connection), IntPtr.Zero);
        uint now = (uint)Marshal.ReadInt32(reply, 8);
        free(reply);
        return now == (focused ? window : NoWindow);
    });

    /// <summary>Asks the one window of the display to close; false as long as there is none.</summary>
    public static bool AskToClose(string display) => WithTheWindow(display, (connection, window) =>
    {
        var message = new CloseMessage
        {
            ResponseType = ClientMessage,
            Format = 32,
            Window = window,
            Type = Atom(connection, "WM_PROTOCOLS"),
            Protocol = Atom(connection, "WM_DELETE_WINDOW"),
        };
        xcb_send_event(connection, 0, window, 0, message);
        // A question with an answer: the server drops what it has not read yet of a client that disconnects.
        Atom(connection, "WM_PROTOCOLS");
        return true;
    });

    /// <summary>Runs the action on the one window of the display; the default when there is none.</summary>
    private static T? WithTheWindow<T>(string display, Func<IntPtr, uint, T> action)
    {
        IntPtr connection = xcb_connect(display, IntPtr.Zero);
        try
        {
            if (xcb_connection_has_error(connection) != 0)
                throw new InvalidOperationException($"the display {display} does not answer");

            // The screens follow each other in the setup, and a screen begins with its root window.
            uint root = (uint)Marshal.ReadInt32(xcb_setup_roots_iterator(xcb_get_setup(connection)).Data);
            IntPtr tree = xcb_query_tree_reply(connection, xcb_query_tree(connection, root), IntPtr.Zero);
            int windows = xcb_query_tree_children_length(tree);
            uint window = windows == 0 ? 0 : (uint)Marshal.ReadInt32(xcb_query_tree_children(tree));
            free(tree);
            if (windows > 1)
                throw new InvalidOperationException($"{windows} windows are open and not one");
            return windows == 0 ? default : action(connection, window);
        }
        finally
        {
            xcb_disconnect(connection);
        }
    }

    private static uint Atom(IntPtr connection, string name)
    {
        IntPtr reply = xcb_intern_atom_reply(
            connection, xcb_intern_atom(connection, 0, (ushort)name.Length, name), IntPtr.Zero);
        uint atom = (uint)Marshal.ReadInt32(reply, 8);
        free(reply);
        return atom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Screens
    {
        public IntPtr Data;
        public int Remaining;
        public int Index;
    }

    // xcb_client_message_event_t, 32 bytes.
    [StructLayout(LayoutKind.Sequential, Size = 32)]
    private struct CloseMessage
    {
        public byte ResponseType;
        public byte Format;
        public ushort Sequence;
        public uint Window;
        public uint Type;
        public uint Protocol;
    }

    [DllImport(Xcb)]
    private static extern IntPtr xcb_connect([MarshalAs(UnmanagedType.LPUTF8Str)] string display, IntPtr screen);

    [DllImport(Xcb)]
    private static extern int xcb_connection_has_error(IntPtr connection);

    [DllImport(Xcb)]
    private static extern void xcb_disconnect(IntPtr connection);

    [DllImport(Xcb)]
    private static extern IntPtr xcb_get_setup(IntPtr connection);

    [DllImport(Xcb)]
    private static extern Screens xcb_setup_roots_iterator(IntPtr setup);

    [DllImport(Xcb)]
    private static extern uint xcb_query_tree(IntPtr connection, uint window);

    [DllImport(Xcb)]
    private static extern IntPtr xcb_query_tree_reply(IntPtr connection, uint cookie, IntPtr error);

    [DllImport(Xcb)]
    private static extern IntPtr xcb_query_tree_children(IntPtr reply);

    [DllImport(Xcb)]
    private static extern int xcb_query_tree_children_length(IntPtr reply);

    [DllImport(Xcb)]
    private static extern uint xcb_intern_atom(
        IntPtr connection, byte onlyIfExists, ushort length, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(Xcb)]
    private static extern IntPtr xcb_intern_atom_reply(IntPtr connection, uint cookie, IntPtr error);

    [DllImport(Xcb)]
    private static extern uint xcb_send_event(
        IntPtr connection, byte propagate, uint destination, uint mask, in CloseMessage message);

    [DllImport(Xcb)]
    private static extern uint xcb_set_input_focus(IntPtr connection, byte revertTo, uint window, uint time);

    [DllImport(Xcb)]
    private static extern uint xcb_get_input_focus(IntPtr connection);

    [DllImport(Xcb)]
    private static extern IntPtr xcb_get_input_focus_reply(IntPtr connection, uint cookie, IntPtr error);

    [DllImport(Xcb)]
    private static extern uint xcb_get_image(
        IntPtr connection, byte format, uint drawable, short x, short y, ushort width, ushort height, uint planes);

    [DllImport(Xcb)]
    private static extern IntPtr xcb_get_image_reply(IntPtr connection, uint cookie, IntPtr error);

    [DllImport(Xcb)]
    private static extern IntPtr xcb_get_image_data(IntPtr reply);

    [DllImport(Xcb)]
    private static extern int xcb_get_image_data_length(IntPtr reply);

    // xcb gives its replies away, and they come from malloc.
    [DllImport("libc.so.6")]
    private static extern void free(IntPtr reply);
}
