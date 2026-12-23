using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DualFrontier.Core.Interop.DevBridge;

namespace DualFrontier.Core.Interop.Tests.DevBridge;

/// <summary>
/// A managed provider of two operations: hello echoes the request, status answers
/// with a reply whose length is read from the context.
/// </summary>
internal static unsafe class ManagedTable
{
    public static DevBridgeTable Over(uint* replyLength) => new()
    {
        StructSize = (uint)sizeof(DevBridgeTable),
        Version = DevBridgeContract.PackedVersion,
        Ctx = replyLength,
        Call = &Call,
    };

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Call(
        void* ctx, uint op, void* req, uint reqLen, void* reply, uint capacity, uint* replyLength)
    {
        *replyLength = 0;
        switch ((DevBridgeOp)op)
        {
            case DevBridgeOp.Hello:
                *replyLength = reqLen;
                if (reqLen > capacity) return (int)DevBridgeStatus.CondBufferTooSmall;
                new ReadOnlySpan<byte>(req, (int)reqLen).CopyTo(new Span<byte>(reply, (int)capacity));
                return (int)DevBridgeStatus.Ok;

            case DevBridgeOp.Status:
                uint needed = *(uint*)ctx;
                *replyLength = needed;
                if (needed > capacity)
                {
                    // The answer grows by one byte between two calls.
                    if (needed <= DevBridgeContract.MaxPayloadBytes) (*(uint*)ctx)++;
                    return (int)DevBridgeStatus.CondBufferTooSmall;
                }
                return (int)DevBridgeStatus.Ok;

            default:
                return (int)DevBridgeStatus.ErrUnsupported;
        }
    }
}
