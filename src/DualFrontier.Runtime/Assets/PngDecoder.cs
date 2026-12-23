using System.Buffers.Binary;
using System.IO.Compression;

namespace DualFrontier.Runtime.Assets;

/// <summary>
/// Reads the PNG files the game ships: 8-bit RGB and RGBA, not interlaced. Anything else throws, so
/// that an unsupported file never turns into wrong pixels. Colour profiles are ignored. Section
/// numbers below are those of RFC 2083.
/// </summary>
public static class PngDecoder
{
    private static readonly byte[] PngSignature = { 137, 80, 78, 71, 13, 10, 26, 10 };

    /// <summary>
    /// The pixels as RGBA; an RGB source gets an opaque alpha.
    /// </summary>
    /// <exception cref="PngDecoderException">Thrown for unsupported PNG variants or malformed data.</exception>
    public static PngImage Decode(ReadOnlySpan<byte> pngBytes)
    {
        if (pngBytes.Length < 8 || !pngBytes[..8].SequenceEqual(PngSignature))
        {
            throw new PngDecoderException("Invalid PNG signature.");
        }

        var idatChunks = new List<byte[]>();
        int width = 0, height = 0;
        int bitDepth = 0, colorType = 0;
        bool seenIhdr = false, seenIend = false;

        int offset = 8;
        while (offset < pngBytes.Length)
        {
            PngChunk chunk = ReadChunk(pngBytes, ref offset);

            if (!VerifyChunkCrc32(chunk))
            {
                throw new PngDecoderException($"Chunk '{chunk.Type}' CRC32 mismatch.");
            }

            switch (chunk.Type)
            {
                case "IHDR":
                    if (seenIhdr)
                    {
                        throw new PngDecoderException("Duplicate IHDR chunk.");
                    }
                    seenIhdr = true;
                    if (chunk.Data.Length != 13)
                    {
                        throw new PngDecoderException($"IHDR chunk wrong size: expected 13, got {chunk.Data.Length}.");
                    }
                    width = ReadBigEndianInt32(chunk.Data, 0);
                    height = ReadBigEndianInt32(chunk.Data, 4);
                    bitDepth = chunk.Data[8];
                    colorType = chunk.Data[9];
                    int compressionMethod = chunk.Data[10];
                    int filterMethod = chunk.Data[11];
                    int interlaceMethod = chunk.Data[12];

                    if (width <= 0 || height <= 0)
                    {
                        throw new PngDecoderException($"Invalid image dimensions: {width}×{height}.");
                    }
                    if (bitDepth != 8)
                    {
                        throw new PngDecoderException($"Unsupported bit depth {bitDepth}; only 8 supported.");
                    }
                    if (colorType != 2 && colorType != 6)
                    {
                        throw new PngDecoderException(
                            $"Unsupported color type {colorType}; only 2 (RGB) and 6 (RGBA) supported.");
                    }
                    if (compressionMethod != 0)
                    {
                        throw new PngDecoderException($"Unsupported compression method {compressionMethod}.");
                    }
                    if (filterMethod != 0)
                    {
                        throw new PngDecoderException($"Unsupported filter method {filterMethod}.");
                    }
                    if (interlaceMethod != 0)
                    {
                        throw new PngDecoderException("Interlaced PNG not supported.");
                    }
                    break;

                case "IDAT":
                    if (!seenIhdr)
                    {
                        throw new PngDecoderException("IDAT chunk before IHDR.");
                    }
                    idatChunks.Add(chunk.Data);
                    break;

                case "IEND":
                    if (!seenIhdr)
                    {
                        throw new PngDecoderException("IEND chunk before IHDR.");
                    }
                    seenIend = true;
                    break;

                default:
                    // Metadata, or a chunk that a supported file does not need.
                    break;
            }

            if (seenIend)
            {
                break;
            }
        }

        if (!seenIhdr)
        {
            throw new PngDecoderException("Missing IHDR chunk.");
        }
        if (!seenIend)
        {
            throw new PngDecoderException("Missing IEND chunk.");
        }
        if (idatChunks.Count == 0)
        {
            throw new PngDecoderException("No IDAT chunks.");
        }

        byte[] pixelBytes = DecompressAndUnfilter(idatChunks, width, height, colorType);

        byte[] rgba8 = colorType == 6 ? pixelBytes : ConvertRgb8ToRgba8(pixelBytes, width, height);

        return new PngImage(width, height, rgba8);
    }

    public static PngImage DecodeFile(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        byte[] bytes = File.ReadAllBytes(path);
        return Decode(bytes);
    }

    private static PngChunk ReadChunk(ReadOnlySpan<byte> data, ref int offset)
    {
        // Length, type, data, checksum (section 3.2).
        if (offset + 8 > data.Length)
        {
            throw new PngDecoderException("Truncated PNG (chunk header).");
        }

        int length = ReadBigEndianInt32(data, offset);
        if (length < 0)
        {
            throw new PngDecoderException($"Invalid chunk length {length}.");
        }
        offset += 4;

        if (offset + 4 + length + 4 > data.Length)
        {
            throw new PngDecoderException($"Truncated PNG (chunk body, type={offset}).");
        }

        string type = System.Text.Encoding.ASCII.GetString(data.Slice(offset, 4));
        offset += 4;

        byte[] chunkData = data.Slice(offset, length).ToArray();
        offset += length;

        uint crc32Stored = (uint)ReadBigEndianInt32(data, offset);
        offset += 4;

        return new PngChunk(type, chunkData, crc32Stored);
    }

    private static bool VerifyChunkCrc32(PngChunk chunk)
        => PngCrc32.Compute(System.Text.Encoding.ASCII.GetBytes(chunk.Type), chunk.Data) == chunk.Crc32Stored;

    private static int ReadBigEndianInt32(ReadOnlySpan<byte> data, int offset)
    {
        return BinaryPrimitives.ReadInt32BigEndian(data.Slice(offset, 4));
    }

    private static byte[] DecompressAndUnfilter(List<byte[]> idatChunks, int width, int height, int colorType)
    {
        int bytesPerPixel = colorType == 6 ? 4 : 3;

        // One compressed stream may be split over several IDAT chunks at any byte.
        int totalLength = 0;
        foreach (byte[] c in idatChunks)
        {
            totalLength += c.Length;
        }
        byte[] compressed = new byte[totalLength];
        int pos = 0;
        foreach (byte[] c in idatChunks)
        {
            Buffer.BlockCopy(c, 0, compressed, pos, c.Length);
            pos += c.Length;
        }

        if (compressed.Length < 2)
        {
            throw new PngDecoderException("IDAT data too short to contain zlib header.");
        }

        // The two bytes of the zlib header (RFC 1950 section 2.2) are skipped. Their check bits and the
        // checksum at the end of the stream are not verified: the chunk checksums cover the same bytes.
        byte cmf = compressed[0];
        if ((cmf & 0x0F) != 8)
        {
            throw new PngDecoderException($"Unsupported zlib compression method {cmf & 0x0F}; expected 8 (DEFLATE).");
        }

        int scanlineLength = width * bytesPerPixel + 1;  // a filter type byte comes first
        int rawTotal = scanlineLength * height;
        byte[] raw;
        try
        {
            using var ms = new MemoryStream(compressed, index: 2, count: compressed.Length - 2, writable: false);
            using var deflate = new DeflateStream(ms, CompressionMode.Decompress);
            using var rawMs = new MemoryStream(rawTotal);
            deflate.CopyTo(rawMs);
            raw = rawMs.ToArray();
        }
        catch (InvalidDataException ex)
        {
            throw new PngDecoderException("Corrupt DEFLATE stream in IDAT chunks.", ex);
        }

        if (raw.Length != rawTotal)
        {
            throw new PngDecoderException(
                $"DEFLATE output size {raw.Length} bytes does not match expected {rawTotal} bytes ({width}×{height}, {bytesPerPixel} bpp).");
        }

        byte[] unfiltered = new byte[width * bytesPerPixel * height];
        UnfilterScanlines(raw, unfiltered, width, height, bytesPerPixel);
        return unfiltered;
    }

    private static void UnfilterScanlines(byte[] raw, byte[] unfiltered, int width, int height, int bytesPerPixel)
    {
        int scanlineLength = width * bytesPerPixel;
        int rawScanlineLength = scanlineLength + 1;

        // The row above the first one counts as zeros (section 6).
        byte[] previousScanline = new byte[scanlineLength];

        for (int y = 0; y < height; y++)
        {
            int rawOffset = y * rawScanlineLength;
            byte filterType = raw[rawOffset];
            ReadOnlySpan<byte> currentRaw = raw.AsSpan(rawOffset + 1, scanlineLength);
            Span<byte> currentOut = unfiltered.AsSpan(y * scanlineLength, scanlineLength);

            switch (filterType)
            {
                case 0: UnfilterNone(currentRaw, currentOut); break;
                case 1: UnfilterSub(currentRaw, currentOut, bytesPerPixel); break;
                case 2: UnfilterUp(currentRaw, currentOut, previousScanline); break;
                case 3: UnfilterAverage(currentRaw, currentOut, previousScanline, bytesPerPixel); break;
                case 4: UnfilterPaeth(currentRaw, currentOut, previousScanline, bytesPerPixel); break;
                default:
                    throw new PngDecoderException($"Unknown filter type {filterType} on scanline {y}.");
            }

            currentOut.CopyTo(previousScanline);
        }
    }

    private static void UnfilterNone(ReadOnlySpan<byte> raw, Span<byte> output)
    {
        raw.CopyTo(output);
    }

    private static void UnfilterSub(ReadOnlySpan<byte> raw, Span<byte> output, int bytesPerPixel)
    {
        for (int i = 0; i < raw.Length; i++)
        {
            byte left = i >= bytesPerPixel ? output[i - bytesPerPixel] : (byte)0;
            output[i] = (byte)(raw[i] + left);
        }
    }

    private static void UnfilterUp(ReadOnlySpan<byte> raw, Span<byte> output, byte[] previousScanline)
    {
        for (int i = 0; i < raw.Length; i++)
        {
            output[i] = (byte)(raw[i] + previousScanline[i]);
        }
    }

    private static void UnfilterAverage(ReadOnlySpan<byte> raw, Span<byte> output, byte[] previousScanline, int bytesPerPixel)
    {
        // The sum is halved without the wrap to a byte that every other step has (section 6.5).
        for (int i = 0; i < raw.Length; i++)
        {
            int left = i >= bytesPerPixel ? output[i - bytesPerPixel] : 0;
            int up = previousScanline[i];
            output[i] = (byte)(raw[i] + ((left + up) >> 1));
        }
    }

    private static void UnfilterPaeth(ReadOnlySpan<byte> raw, Span<byte> output, byte[] previousScanline, int bytesPerPixel)
    {
        for (int i = 0; i < raw.Length; i++)
        {
            byte a = i >= bytesPerPixel ? output[i - bytesPerPixel] : (byte)0;
            byte b = previousScanline[i];
            byte c = i >= bytesPerPixel ? previousScanline[i - bytesPerPixel] : (byte)0;
            output[i] = (byte)(raw[i] + PaethPredictor(a, b, c));
        }
    }

    private static byte PaethPredictor(byte a, byte b, byte c)
    {
        // a is the byte to the left, b the one above, c the one above a. The order of the tests breaks
        // ties and is part of the format (section 6.6).
        int p = a + b - c;
        int pa = Math.Abs(p - a);
        int pb = Math.Abs(p - b);
        int pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc)
        {
            return a;
        }
        if (pb <= pc)
        {
            return b;
        }
        return c;
    }

    private static byte[] ConvertRgb8ToRgba8(byte[] rgb, int width, int height)
    {
        byte[] rgba = new byte[width * height * 4];
        int srcIdx = 0;
        int dstIdx = 0;
        for (int i = 0; i < width * height; i++)
        {
            rgba[dstIdx + 0] = rgb[srcIdx + 0];
            rgba[dstIdx + 1] = rgb[srcIdx + 1];
            rgba[dstIdx + 2] = rgb[srcIdx + 2];
            rgba[dstIdx + 3] = 255;
            srcIdx += 3;
            dstIdx += 4;
        }
        return rgba;
    }
}
