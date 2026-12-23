using System;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DualFrontier.Core.Interop.DevBridge;

namespace DualFrontier.DevBridge;

/// <summary>
/// One connection. A thread of its own reads from it and the reply thread writes to it; ending it from
/// any thread wakes both.
/// </summary>
internal sealed class BridgeClient
{
    /// <summary>No operation takes a request as long as this; a longer one is read and thrown away.</summary>
    internal const int MaxRequestBytes = 1 << 20;

    private readonly Socket _socket;

    /// <param name="socket">Belongs to this object from now on.</param>
    /// <param name="patience">How long a write waits for a tool that does not read.</param>
    public BridgeClient(Socket socket, TimeSpan patience)
    {
        _socket = socket;
        _socket.SendTimeout = (int)patience.TotalMilliseconds;
    }

    /// <summary>Set under the lock of the host.</summary>
    public bool HasEnded { get; set; }

    /// <summary>
    /// Whether the reading thread has something to find: bytes, or the end of the stream after the tool
    /// has left. True as well for a connection that has been closed here.
    /// </summary>
    public bool HasInput()
    {
        try
        {
            return _socket.Poll(0, SelectMode.SelectRead);
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            return true;
        }
    }

    /// <summary>
    /// Whether the tool has closed its end, also when bytes of it are still unread. A tool that closed only
    /// its sending half is not seen: that shows at the end of the stream alone.
    /// </summary>
    public bool HasLeft()
    {
        try
        {
            // An empty write fails on a connection that the other side has closed and does nothing on
            // any other, not even wait for a tool that does not read.
            _socket.Send(ReadOnlySpan<byte>.Empty);
            return false;
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            return true;
        }
    }

    /// <summary>
    /// Reads the next message. False at the end of the stream and for a message that no tool may send,
    /// which leaves the place of the next one unknown.
    /// </summary>
    /// <param name="header">The header.</param>
    /// <param name="payload">The request, or null when it was longer than <see cref="MaxRequestBytes"/>.</param>
    public bool TryRead(out DevBridgeMessage header, out byte[]? payload)
    {
        payload = null;
        Span<byte> head = stackalloc byte[Unsafe.SizeOf<DevBridgeMessage>()];
        if (!TryFill(head))
        {
            header = default;
            return false;
        }

        header = MemoryMarshal.Read<DevBridgeMessage>(head);
        if (header.PayloadLength > DevBridgeContract.MaxPayloadBytes || header.Status != DevBridgeStatus.Ok)
            return false;
        if (header.PayloadLength > MaxRequestBytes)
            return TrySkip((int)header.PayloadLength);
        payload = new byte[header.PayloadLength];
        return TryFill(payload);
    }

    /// <summary>Writes one message. It throws when the tool has gone or does not read.</summary>
    public void Write(DevBridgeMessage header, ReadOnlySpan<byte> payload)
    {
        Send(MemoryMarshal.AsBytes(new ReadOnlySpan<DevBridgeMessage>(in header)));
        Send(payload);
    }

    /// <summary>Closes the connection.</summary>
    public void Close()
    {
        try
        {
            // Wakes a thread that waits in the socket, which closing alone does not promise.
            _socket.Shutdown(SocketShutdown.Both);
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            // The tool was faster.
        }
        _socket.Dispose();
    }

    private bool TryFill(Span<byte> buffer)
    {
        while (!buffer.IsEmpty)
        {
            int read = _socket.Receive(buffer);
            if (read == 0)
                return false;
            buffer = buffer[read..];
        }
        return true;
    }

    private bool TrySkip(int length)
    {
        var scratch = new byte[64 * 1024];
        for (; length > 0; length -= Math.Min(length, scratch.Length))
        {
            if (!TryFill(scratch.AsSpan(0, Math.Min(length, scratch.Length))))
                return false;
        }
        return true;
    }

    private void Send(ReadOnlySpan<byte> bytes)
    {
        while (!bytes.IsEmpty)
            bytes = bytes[_socket.Send(bytes)..];
    }
}
