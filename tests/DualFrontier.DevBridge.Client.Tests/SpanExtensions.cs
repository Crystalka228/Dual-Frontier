using System;

namespace DualFrontier.DevBridge.Client.Tests;

internal static class SpanExtensions
{
    public static ReadOnlySpan<byte> AsSpanFrom(this byte[] bytes, int start) => bytes.AsSpan(start);
}
