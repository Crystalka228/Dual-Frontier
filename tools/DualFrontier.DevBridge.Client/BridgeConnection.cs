using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using DualFrontier.Core.Interop.DevBridge;

namespace DualFrontier.DevBridge.Client;

/// <summary>
/// The socket of the contract: messages of a <see cref="DevBridgeMessage"/> header and a payload.
/// Replies overtake each other, so one reader hands each to the request with its id, and a request
/// that nobody waits for any more has its reply read and dropped.
/// </summary>
internal sealed class BridgeConnection : IAsyncDisposable
{
    private static readonly int HeaderLength = Marshal.SizeOf<DevBridgeMessage>();

    private readonly Socket _socket;
    private readonly NetworkStream _stream;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly object _gate = new();
    private readonly Dictionary<uint, (DevBridgeOp Op, TaskCompletionSource<BridgeReply> Reply)> _waiting = new();
    private readonly Task _reader;
    private ConnectionEndedException? _ended;
    private uint _lastId;

    // A message was given up half way, so nothing more can be sent. The engine did not read; it did not leave.
    private bool _cutShort;

    private BridgeConnection(Socket socket)
    {
        _socket = socket;
        _stream = new NetworkStream(socket, ownsSocket: false);
        _reader = Task.Run(ReadRepliesAsync);
    }

    /// <exception cref="SocketException">Nothing listens at the path.</exception>
    public static async Task<BridgeConnection> OpenAsync(string socketPath, CancellationToken cancellation)
    {
        Socket socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), cancellation).ConfigureAwait(false);
        }
        catch
        {
            socket.Dispose();
            throw;
        }

        return new BridgeConnection(socket);
    }

    /// <summary>The engine closed the connection, or it broke.</summary>
    public bool Ended
    {
        get
        {
            lock (_gate)
            {
                return _ended is not null;
            }
        }
    }

    /// <summary>
    /// Sends one request and waits for its reply. <paramref name="replyTimeout"/> bounds the sending and the
    /// waiting each, because an engine that has stopped reading holds up both.
    /// </summary>
    /// <exception cref="ConnectionEndedException">The connection ended first.</exception>
    /// <exception cref="TimeoutException">The engine did not read the request, or did not answer it, in time.</exception>
    public async Task<BridgeReply> SendAsync(
        DevBridgeOp op, ReadOnlyMemory<byte> request, TimeSpan replyTimeout, CancellationToken cancellation)
    {
        TaskCompletionSource<BridgeReply> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        uint id;
        lock (_gate)
        {
            ThrowIfOver();
            id = ++_lastId;
            _waiting.Add(id, (op, reply));
        }

        try
        {
            byte[] message = new byte[HeaderLength + request.Length];
            DevBridgeMessage header = new()
            {
                PayloadLength = (uint)request.Length,
                Op = op,
                RequestId = id,
                Status = DevBridgeStatus.Ok,
            };
            MemoryMarshal.Write(message.AsSpan(), in header);
            request.Span.CopyTo(message.AsSpan(HeaderLength));

            if (!await _writeGate.WaitAsync(replyTimeout, cancellation).ConfigureAwait(false))
            {
                throw new TimeoutException();
            }

            try
            {
                await WriteAsync(message, replyTimeout, cancellation).ConfigureAwait(false);
            }
            finally
            {
                _writeGate.Release();
            }

            return await reply.Task.WaitAsync(replyTimeout, cancellation).ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
            {
                _waiting.Remove(id);
            }
        }
    }

    private void ThrowIfOver()
    {
        if (_cutShort)
        {
            throw new TimeoutException();
        }

        if (_ended is not null)
        {
            throw _ended;
        }
    }

    private async Task WriteAsync(byte[] message, TimeSpan timeout, CancellationToken cancellation)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(timeout);
        try
        {
            await _stream.WriteAsync(message, limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Part of the message may be on its way, and the engine would read the next one as the rest of it.
            lock (_gate)
            {
                _cutShort = true;
            }

            Shutdown();
            cancellation.ThrowIfCancellationRequested();
            throw new TimeoutException();
        }
        catch (IOException)
        {
            // The peer is gone. The reader notices too and says how.
        }
    }

    private void Shutdown()
    {
        try
        {
            _socket.Shutdown(SocketShutdown.Both);
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            // Already gone.
        }
    }

    public async ValueTask DisposeAsync()
    {
        Shutdown();
        _socket.Dispose();
        await _reader.ConfigureAwait(false);
        _stream.Dispose();
        _writeGate.Dispose();
    }

    private async Task ReadRepliesAsync()
    {
        ConnectionEndedException end;
        try
        {
            byte[] header = new byte[HeaderLength];
            while (true)
            {
                int got = await ReadAsFarAsPossibleAsync(header).ConfigureAwait(false);
                if (got == 0)
                {
                    end = new ConnectionEndedException("the engine closed the connection");
                    break;
                }

                if (got < header.Length)
                {
                    end = new ConnectionEndedException("the connection ended in the middle of a message header");
                    break;
                }

                DevBridgeMessage message = MemoryMarshal.Read<DevBridgeMessage>(header);
                if (message.PayloadLength > DevBridgeContract.MaxPayloadBytes)
                {
                    end = new ConnectionEndedException(
                        $"a message claims {message.PayloadLength} bytes, more than the contract allows",
                        protocolViolation: true);
                    break;
                }

                byte[] payload = new byte[message.PayloadLength];
                int body = await ReadAsFarAsPossibleAsync(payload).ConfigureAwait(false);
                if (body < payload.Length)
                {
                    end = new ConnectionEndedException(
                        $"the connection ended in the middle of a message: {body} of {payload.Length} bytes came");
                    break;
                }

                if (!TryAnswer(message, payload))
                {
                    end = new ConnectionEndedException(
                        $"the reply to request {message.RequestId} names another operation", protocolViolation: true);
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            end = new ConnectionEndedException($"the connection broke: {ex.Message}");
        }

        List<TaskCompletionSource<BridgeReply>> abandoned = new();
        bool cutShort;
        lock (_gate)
        {
            _ended = end;
            cutShort = _cutShort;
            foreach ((DevBridgeOp _, TaskCompletionSource<BridgeReply> reply) in _waiting.Values)
            {
                abandoned.Add(reply);
            }

            _waiting.Clear();
        }

        foreach (TaskCompletionSource<BridgeReply> reply in abandoned)
        {
            reply.TrySetException(cutShort ? new TimeoutException() : end);
        }
    }

    private bool TryAnswer(DevBridgeMessage message, byte[] payload)
    {
        lock (_gate)
        {
            if (!_waiting.TryGetValue(message.RequestId, out (DevBridgeOp Op, TaskCompletionSource<BridgeReply> Reply) waiting))
            {
                return true;
            }

            if (waiting.Op != message.Op)
            {
                return false;
            }

            _waiting.Remove(message.RequestId);
            waiting.Reply.TrySetResult(new BridgeReply(message.Status, payload));
            return true;
        }
    }

    private async Task<int> ReadAsFarAsPossibleAsync(byte[] buffer)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int read = await _stream.ReadAsync(buffer.AsMemory(total)).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }
}
