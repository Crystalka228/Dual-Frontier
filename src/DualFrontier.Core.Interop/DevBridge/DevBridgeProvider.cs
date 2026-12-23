using System;

namespace DualFrontier.Core.Interop.DevBridge;

/// <summary>
/// Calls one provider of the development bridge through its table, the same way
/// for the native and the managed one. It neither knows nor checks threads: the
/// caller is on the thread of the operation's group.
/// </summary>
public sealed unsafe class DevBridgeProvider
{
    private readonly DevBridgeTable _table;

    // The world the native table points into, or null. Holding it keeps the
    // finalizer away, and a disposed world is refused here because the native side
    // could not tell.
    private readonly NativeWorld? _world;

    /// <exception cref="ArgumentException">
    /// The table is shorter than this build knows, has no function, or is of
    /// another major version of the contract.
    /// </exception>
    public DevBridgeProvider(DevBridgeTable table) : this(table, null) { }

    internal DevBridgeProvider(DevBridgeTable table, NativeWorld? world)
    {
        if (table.StructSize < (uint)sizeof(DevBridgeTable))
        {
            throw new ArgumentException(
                $"The bridge table is {table.StructSize} bytes long and this build needs " +
                $"{sizeof(DevBridgeTable)}.", nameof(table));
        }
        if (table.Version >> 16 != DevBridgeContract.VersionMajor)
        {
            throw new ArgumentException(
                $"The bridge table speaks contract {table.Version >> 16}.{table.Version & 0xFFFF} " +
                $"and this build needs {DevBridgeContract.VersionMajor}.x.", nameof(table));
        }
        if (table.Call == null)
        {
            throw new ArgumentException("The bridge table has no function.", nameof(table));
        }

        _table = table;
        _world = world;
    }

    /// <summary>The contract version of the provider, packed as in the table.</summary>
    public uint Version => _table.Version;

    /// <summary>
    /// Asks once.
    /// </summary>
    /// <param name="op">The operation.</param>
    /// <param name="request">Exactly the request the header describes; empty for none.</param>
    /// <param name="reply">Where the reply goes; empty to ask for the size.</param>
    /// <param name="replyLength">
    /// The length of the reply, or with <see cref="DevBridgeStatus.CondBufferTooSmall"/>
    /// the length that <paramref name="reply"/> needs.
    /// </param>
    public DevBridgeStatus Call(
        DevBridgeOp op, ReadOnlySpan<byte> request, Span<byte> reply, out int replyLength)
    {
        replyLength = 0;
        if (_world is not null && _world.HandleForInternalUse == IntPtr.Zero)
        {
            return DevBridgeStatus.ErrInvalidHandle;
        }

        uint length = 0;
        int status;
        fixed (byte* requestPtr = request)
        fixed (byte* replyPtr = reply)
        {
            status = _table.Call(
                _table.Ctx, (uint)op, requestPtr, (uint)request.Length,
                replyPtr, (uint)reply.Length, &length);
        }
        GC.KeepAlive(this);

        replyLength = (int)Math.Min(length, int.MaxValue);
        return (DevBridgeStatus)status;
    }

    /// <summary>
    /// Asks, and grows <paramref name="buffer"/> until the reply fits. The answer is
    /// <see cref="DevBridgeStatus.CondBufferTooSmall"/> only for a reply longer than
    /// <see cref="DevBridgeContract.MaxPayloadBytes"/>, which no message can carry.
    /// </summary>
    public DevBridgeStatus CallGrowing(
        DevBridgeOp op, ReadOnlySpan<byte> request, ref byte[] buffer, out int replyLength)
    {
        while (true)
        {
            DevBridgeStatus status = Call(op, request, buffer, out replyLength);
            if (status != DevBridgeStatus.CondBufferTooSmall ||
                replyLength > DevBridgeContract.MaxPayloadBytes ||
                buffer.Length >= DevBridgeContract.MaxPayloadBytes)
            {
                return status;
            }

            // At least doubled, so that a reply that grows between two calls cannot
            // keep the loop going.
            long size = Math.Max(replyLength, 2L * buffer.Length);
            buffer = new byte[Math.Min(size, DevBridgeContract.MaxPayloadBytes)];
        }
    }
}
