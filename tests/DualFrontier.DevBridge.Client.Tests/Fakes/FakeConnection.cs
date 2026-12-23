using System;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using DualFrontier.Core.Interop.DevBridge;

namespace DualFrontier.DevBridge.Client.Tests.Fakes;

/// <summary>The engine's end of one connection; a test can answer, garble or end it.</summary>
internal sealed class FakeConnection
{
    private readonly Socket _socket;
    private readonly object _gate = new();

    public FakeConnection(Socket socket) => _socket = socket;

    public void Reply(FakeRequest request, byte[]? payload = null, DevBridgeStatus status = DevBridgeStatus.Ok)
        => Send(Message(request.Op, request.Id, status, payload ?? Array.Empty<byte>()));

    public void Refuse(FakeRequest request, DevBridgeStatus status, string explanation = "")
        => Reply(request, Encoding.UTF8.GetBytes(explanation), status);

    public static byte[] Message(DevBridgeOp op, uint id, DevBridgeStatus status, byte[] payload)
    {
        byte[] message = new byte[16 + payload.Length];
        DevBridgeMessage header = new()
        {
            PayloadLength = (uint)payload.Length,
            Op = op,
            RequestId = id,
            Status = status,
        };
        MemoryMarshal.Write(message.AsSpan(), in header);
        payload.CopyTo(message, 16);
        return message;
    }

    /// <summary>Raw bytes, for a message cut short or a header that lies.</summary>
    public void Send(byte[] bytes)
    {
        lock (_gate)
        {
            try
            {
                _socket.Send(bytes);
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
            {
                // The client is gone.
            }
        }
    }

    public void Close()
    {
        try
        {
            _socket.Shutdown(SocketShutdown.Both);
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
        }

        _socket.Dispose();
    }
}
