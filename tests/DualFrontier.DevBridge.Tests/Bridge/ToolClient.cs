using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using DualFrontier.Core.Interop.DevBridge;

namespace DualFrontier.DevBridge.Tests.Bridge;

/// <summary>A tool at the other end of the socket, written against the header alone.</summary>
internal sealed class ToolClient : IDisposable
{
    private readonly Socket _socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
    private readonly Dictionary<uint, Reply> _early = new();
    private uint _lastId;

    internal ToolClient(string path)
    {
        // Stops a hang of the engine from becoming a hang of the test.
        _socket.ReceiveTimeout = _socket.SendTimeout = (int)EngineFixture.Patience.TotalMilliseconds;
        _socket.Connect(new UnixDomainSocketEndPoint(path));
    }

    /// <summary>How long one receive waits before it throws. Set it for an answer that must not come late.</summary>
    internal TimeSpan LongestWait { set => _socket.ReceiveTimeout = (int)value.TotalMilliseconds; }

    internal readonly record struct Reply(DevBridgeStatus Status, DevBridgeOp Op, byte[] Payload)
    {
        internal string Text => Encoding.UTF8.GetString(Payload);
        internal T As<T>() where T : unmanaged => MemoryMarshal.Read<T>(Payload);
        internal JsonElement Json => JsonDocument.Parse(Payload).RootElement;
    }

    internal Reply Ask(DevBridgeOp op, params byte[][] parts) => Receive(Send(op, parts));

    /// <summary>Sends a request and returns its number.</summary>
    internal uint Send(DevBridgeOp op, params byte[][] parts)
    {
        byte[] payload = Join(parts);
        SendRaw(Bytes(new DevBridgeMessage { PayloadLength = (uint)payload.Length, Op = op, RequestId = ++_lastId }), payload);
        return _lastId;
    }

    internal void SendRaw(params byte[][] parts)
    {
        ReadOnlySpan<byte> all = Join(parts);
        while (!all.IsEmpty)
            all = all[_socket.Send(all)..];
    }

    /// <summary>The reply to one request. Replies to others that come before it are kept.</summary>
    internal Reply Receive(uint id)
    {
        Reply reply;
        while (!_early.Remove(id, out reply))
        {
            (uint nextId, Reply next) = ReceiveNext();
            _early.Add(nextId, next);
        }
        return reply;
    }

    internal (uint Id, Reply Reply) ReceiveNext()
    {
        var header = MemoryMarshal.Read<DevBridgeMessage>(Fill(16));
        return (header.RequestId, new Reply(header.Status, header.Op, Fill((int)header.PayloadLength)));
    }

    /// <summary>True when the engine closes the connection without another byte.</summary>
    internal bool IsClosedByEngine()
    {
        try
        {
            return _socket.Receive(new byte[1]) == 0;
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionReset)
        {
            return true;
        }
    }

    internal static byte[] Bytes<T>(T value) where T : unmanaged
        => MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in value)).ToArray();

    public void Dispose() => _socket.Dispose();

    private byte[] Fill(int length)
    {
        var bytes = new byte[length];
        for (int at = 0; at < length;)
        {
            int read = _socket.Receive(bytes.AsSpan(at));
            if (read == 0)
                throw new InvalidOperationException("The engine closed the connection.");
            at += read;
        }
        return bytes;
    }

    private static byte[] Join(byte[][] parts)
    {
        var all = new List<byte>();
        foreach (byte[] part in parts)
            all.AddRange(part);
        return all.ToArray();
    }
}

/// <summary>The requests that are more than an operation number.</summary>
internal static class ToolRequests
{
    internal static ToolClient.Reply Step(this ToolClient tool, uint ticks)
        => tool.Ask(DevBridgeOp.SimStep, ToolClient.Bytes(new DevBridgeSimStepRequest { Ticks = ticks }));

    internal static ToolClient.Reply Read(this ToolClient tool, ulong entity, string name)
        => tool.Ask(
            DevBridgeOp.ComponentRead,
            ToolClient.Bytes(new DevBridgeComponentReadRequest { Entity = entity, NameLength = LengthOf(name) }),
            Encoding.UTF8.GetBytes(name));

    internal static ToolClient.Reply Query(this ToolClient tool, string name, uint offset = 0, uint limit = 1000)
        => tool.Ask(
            DevBridgeOp.EntityQuery,
            ToolClient.Bytes(new DevBridgeEntityQueryRequest { Offset = offset, Limit = limit, NameLength = LengthOf(name) }),
            Encoding.UTF8.GetBytes(name));

    internal static ToolClient.Reply LogTail(this ToolClient tool, uint lines, string filter = "")
        => tool.Ask(
            DevBridgeOp.LogTail,
            ToolClient.Bytes(new DevBridgeLogTailRequest { MaxLines = lines, FilterLength = LengthOf(filter) }),
            Encoding.UTF8.GetBytes(filter));

    internal static ToolClient.Reply MoveCamera(this ToolClient tool, float x, float y, float zoom)
        => tool.Ask(DevBridgeOp.CameraSet, ToolClient.Bytes(new DevBridgeCameraSetRequest { X = x, Y = y, Zoom = zoom }));

    /// <summary>The entities of a list reply, and how many there are in all.</summary>
    internal static (ulong[] Entities, uint Total) AsEntities(this ToolClient.Reply reply)
    {
        var head = reply.As<DevBridgeList>();
        ulong[] entities = MemoryMarshal.Cast<byte, ulong>(reply.Payload.AsSpan(8)).ToArray();
        if (entities.Length != head.Count)
            throw new InvalidOperationException($"The list says {head.Count} and holds {entities.Length}.");
        return (entities, head.Total);
    }

    private static uint LengthOf(string text) => (uint)Encoding.UTF8.GetByteCount(text);
}
