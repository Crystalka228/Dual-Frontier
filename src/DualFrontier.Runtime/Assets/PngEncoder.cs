using System.Buffers.Binary;
using System.IO.Compression;

namespace DualFrontier.Runtime.Assets;

/// <summary>
/// Writes 8-bit RGB and RGBA pictures as PNG. No row is filtered: the pictures are made to be looked
/// at and compared, and the smaller file is not worth the code.
/// </summary>
public static class PngEncoder
{
    private const byte ColorTypeRgb = 2;
    private const byte ColorTypeRgba = 6;
    private const byte FilterNone = 0;
    private const int HeaderLength = 13;
    private const int ChunkOverhead = 12;

    private static ReadOnlySpan<byte> Signature => [137, 80, 78, 71, 13, 10, 26, 10];

    /// <param name="width">Pixels in a row.</param>
    /// <param name="height">Rows, the top one first.</param>
    /// <param name="pixels">Red, green and blue for every pixel, with no gap between rows.</param>
    public static byte[] EncodeRgb8(int width, int height, ReadOnlySpan<byte> pixels)
        => Encode(width, height, pixels, ColorTypeRgb, bytesPerPixel: 3);

    /// <param name="width">Pixels in a row.</param>
    /// <param name="height">Rows, the top one first.</param>
    /// <param name="pixels">
    /// Red, green, blue and an alpha the colours are not multiplied by, with no gap between rows.
    /// </param>
    public static byte[] EncodeRgba8(int width, int height, ReadOnlySpan<byte> pixels)
        => Encode(width, height, pixels, ColorTypeRgba, bytesPerPixel: 4);

    private static byte[] Encode(
        int width, int height, ReadOnlySpan<byte> pixels, byte colorType, int bytesPerPixel)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (pixels.Length != (long)width * height * bytesPerPixel)
        {
            throw new ArgumentException(
                $"{pixels.Length} bytes are not {width}x{height} pixels of {bytesPerPixel} bytes.", nameof(pixels));
        }

        // The rest of the header stays zero: deflate, adaptive filtering, not interlaced.
        Span<byte> header = stackalloc byte[HeaderLength];
        header.Clear();
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], height);
        header[8] = 8;
        header[9] = colorType;

        using MemoryStream compressed = Compress(pixels, width * bytesPerPixel);
        ReadOnlySpan<byte> imageData = compressed.GetBuffer().AsSpan(0, (int)compressed.Length);

        byte[] png = new byte[Signature.Length + HeaderLength + imageData.Length + 3 * ChunkOverhead];
        Signature.CopyTo(png);
        Span<byte> rest = png.AsSpan(Signature.Length);
        rest = WriteChunk(rest, "IHDR"u8, header);
        rest = WriteChunk(rest, "IDAT"u8, imageData);
        WriteChunk(rest, "IEND"u8, ReadOnlySpan<byte>.Empty);
        return png;
    }

    private static MemoryStream Compress(ReadOnlySpan<byte> pixels, int rowLength)
    {
        var compressed = new MemoryStream();
        using var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true);
        for (int offset = 0; offset < pixels.Length; offset += rowLength)
        {
            zlib.WriteByte(FilterNone);
            zlib.Write(pixels.Slice(offset, rowLength));
        }
        return compressed;
    }

    private static Span<byte> WriteChunk(
        Span<byte> destination, scoped ReadOnlySpan<byte> type, scoped ReadOnlySpan<byte> data)
    {
        BinaryPrimitives.WriteInt32BigEndian(destination, data.Length);
        type.CopyTo(destination[4..]);
        data.CopyTo(destination[8..]);
        BinaryPrimitives.WriteUInt32BigEndian(destination[(8 + data.Length)..], PngCrc32.Compute(type, data));
        return destination[(ChunkOverhead + data.Length)..];
    }
}
