using System;
using System.Runtime.InteropServices;
using DualFrontier.Runtime.Native.Xcb;

namespace DualFrontier.Runtime.Tests;

/// <summary>
/// The keyboard and the mouse of an X server, moved through its XTEST extension. What it does goes to whoever has
/// the focus, so it is for a <see cref="DualFrontier.Tests.Shared.VirtualDisplay"/> only. The request is put
/// together here, because the library for it need not be installed.
/// </summary>
internal sealed unsafe class XServerHand : IDisposable
{
    private const string Xcb = "libxcb.so.1";
    private const byte FakeInput = 2;

    // SetInputFocus: back to the root when the window goes.
    private const byte RevertToPointerRoot = 1;

    private readonly IntPtr _connection;
    private readonly byte _xtest;
    private readonly uint _root;

    public XServerHand(string display)
    {
        _connection = XcbApi.xcb_connect(display, out _);
        if (XcbApi.xcb_connection_has_error(_connection) != 0)
            throw new InvalidOperationException($"the display {display} does not answer");
        _root = Marshal.PtrToStructure<XcbScreen>(
            XcbApi.xcb_setup_roots_iterator(XcbApi.xcb_get_setup(_connection)).data).root;

        IntPtr reply = xcb_query_extension_reply(
            _connection, xcb_query_extension(_connection, 5, "XTEST"), IntPtr.Zero);
        bool present = Marshal.ReadByte(reply, 8) != 0;
        _xtest = Marshal.ReadByte(reply, 9);
        XcbApi.free(reply);
        if (!present)
            throw new InvalidOperationException("the X server has no XTEST extension");
    }

    public uint Root => _root;

    public void Key(byte keycode, bool down)
        => Fake(down ? XcbConstants.XCB_KEY_PRESS : XcbConstants.XCB_KEY_RELEASE, keycode, 0, 0);

    public void Button(byte button, bool down)
        => Fake(down ? XcbConstants.XCB_BUTTON_PRESS : XcbConstants.XCB_BUTTON_RELEASE, button, 0, 0);

    /// <summary>Moves the pointer to a place of the screen.</summary>
    public void MoveTo(short x, short y) => Fake(XcbConstants.XCB_MOTION_NOTIFY, detail: 0, x, y);

    /// <summary>Gives the focus to a window, or takes it from every one with <see cref="Root"/>.</summary>
    public void Focus(uint window)
    {
        xcb_set_input_focus(_connection, RevertToPointerRoot, window, time: 0);
        XcbApi.xcb_flush(_connection);
    }

    public void Dispose() => XcbApi.xcb_disconnect(_connection);

    private void Fake(byte type, byte detail, short x, short y)
    {
        // xcb_test_fake_input_request_t. libxcb writes the opcode and the length.
        byte* request = stackalloc byte[36];
        new Span<byte>(request, 36).Clear();
        request[1] = FakeInput;
        request[4] = type;
        request[5] = detail;
        *(uint*)(request + 12) = _root;
        *(short*)(request + 24) = x;
        *(short*)(request + 26) = y;

        // libxcb needs two free places before the first part.
        IoVector* parts = stackalloc IoVector[3];
        new Span<IoVector>(parts, 3).Clear();
        parts[2] = new IoVector { Base = request, Length = 36 };
        var protocol = new ProtocolRequest { Count = 1, Extension = null, Opcode = _xtest, IsVoid = 1 };
        xcb_send_request(_connection, 0, parts + 2, &protocol);
        XcbApi.xcb_flush(_connection);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoVector
    {
        public void* Base;
        public nuint Length;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProtocolRequest
    {
        public nuint Count;
        public void* Extension;
        public byte Opcode;
        public byte IsVoid;
    }

    [DllImport(Xcb)]
    private static extern uint xcb_send_request(IntPtr connection, int flags, IoVector* parts, ProtocolRequest* request);

    [DllImport(Xcb)]
    private static extern uint xcb_query_extension(
        IntPtr connection, ushort length, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(Xcb)]
    private static extern IntPtr xcb_query_extension_reply(IntPtr connection, uint cookie, IntPtr error);

    [DllImport(Xcb)]
    private static extern uint xcb_set_input_focus(IntPtr connection, byte revertTo, uint window, uint time);
}
