using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DualFrontier.Core.Interop.DevBridge;

namespace DualFrontier.DevBridge;

/// <summary>
/// The buffer of the caller. A reply is announced whole with <see cref="Reserve"/> before anything is
/// written or done, so one that does not fit changes nothing.
/// </summary>
internal ref struct ReplyBuffer
{
    private readonly Span<byte> _bytes;
    private int _written;

    public ReplyBuffer(Span<byte> bytes) => _bytes = bytes;

    /// <summary>The length announced last.</summary>
    public int Length { get; private set; }

    /// <summary>Announces the length of the reply. Go on only with <see cref="DevBridgeStatus.Ok"/>.</summary>
    public DevBridgeStatus Reserve(long length)
    {
        Length = (int)Math.Min(length, int.MaxValue);
        return length <= _bytes.Length ? DevBridgeStatus.Ok : DevBridgeStatus.CondBufferTooSmall;
    }

    /// <summary>Appends bytes that were announced.</summary>
    public void Append(scoped ReadOnlySpan<byte> bytes)
    {
        bytes.CopyTo(_bytes[_written..]);
        _written += bytes.Length;
    }

    /// <summary>Appends a struct that was announced.</summary>
    public void Append<T>(T value) where T : unmanaged
    {
        MemoryMarshal.Write(_bytes[_written..], in value);
        _written += Unsafe.SizeOf<T>();
    }

    /// <summary>Announces and writes a reply that is one struct.</summary>
    public DevBridgeStatus Write<T>(T value) where T : unmanaged
    {
        DevBridgeStatus status = Reserve(Unsafe.SizeOf<T>());
        if (status == DevBridgeStatus.Ok)
            Append(value);
        return status;
    }

    /// <summary>Announces and writes a reply that is ready as bytes.</summary>
    public DevBridgeStatus Write(scoped ReadOnlySpan<byte> bytes)
    {
        DevBridgeStatus status = Reserve(bytes.Length);
        if (status == DevBridgeStatus.Ok)
            Append(bytes);
        return status;
    }
}
