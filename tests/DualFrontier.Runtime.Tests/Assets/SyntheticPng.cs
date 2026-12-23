using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace DualFrontier.Runtime.Tests.Assets;

/// <summary>
/// Writes PNG files for the tests, valid and broken ones. It shares nothing with the decoder it feeds, so
/// that a mistake there is not repeated here.
/// </summary>
internal static class SyntheticPng
{
    public static readonly byte[] Signature = { 137, 80, 78, 71, 13, 10, 26, 10 };

    /// <summary>
    /// A whole picture of 8 bits for each channel, every row with the same filter. The filters are written from
    /// their definition, the reverse of what the decoder does.
    /// </summary>
    public static byte[] Build(int width, int height, byte colorType, byte[] pixels, byte filterType)
    {
        int bytesPerPixel = colorType == 6 ? 4 : 3;
        int scanlineLength = width * bytesPerPixel;
        if (pixels.Length != scanlineLength * height)
        {
            throw new ArgumentException("Pixel buffer size mismatch.");
        }

        byte[] filtered = new byte[(scanlineLength + 1) * height];
        byte[] previousScanline = new byte[scanlineLength];
        for (int y = 0; y < height; y++)
        {
            int srcOffset = y * scanlineLength;
            int dstOffset = y * (scanlineLength + 1);
            filtered[dstOffset] = filterType;
            ReadOnlySpan<byte> current = pixels.AsSpan(srcOffset, scanlineLength);

            switch (filterType)
            {
                case 0:
                    current.CopyTo(filtered.AsSpan(dstOffset + 1, scanlineLength));
                    break;
                case 1:
                    // Sub(x) = Raw(x) - Raw(x - bpp).
                    for (int i = 0; i < scanlineLength; i++)
                    {
                        byte left = i >= bytesPerPixel ? current[i - bytesPerPixel] : (byte)0;
                        filtered[dstOffset + 1 + i] = (byte)(current[i] - left);
                    }
                    break;
                case 2:
                    // Up(x) = Raw(x) - Prior(x).
                    for (int i = 0; i < scanlineLength; i++)
                    {
                        filtered[dstOffset + 1 + i] = (byte)(current[i] - previousScanline[i]);
                    }
                    break;
                case 3:
                    // Average(x) = Raw(x) - floor((Raw(x - bpp) + Prior(x)) / 2).
                    for (int i = 0; i < scanlineLength; i++)
                    {
                        int left = i >= bytesPerPixel ? current[i - bytesPerPixel] : 0;
                        int up = previousScanline[i];
                        filtered[dstOffset + 1 + i] = (byte)(current[i] - ((left + up) >> 1));
                    }
                    break;
                case 4:
                    // Paeth(x) = Raw(x) - PaethPredictor(Raw(x - bpp), Prior(x), Prior(x - bpp)).
                    for (int i = 0; i < scanlineLength; i++)
                    {
                        byte a = i >= bytesPerPixel ? current[i - bytesPerPixel] : (byte)0;
                        byte b = previousScanline[i];
                        byte c = i >= bytesPerPixel ? previousScanline[i - bytesPerPixel] : (byte)0;
                        filtered[dstOffset + 1 + i] = (byte)(current[i] - PaethPredictor(a, b, c));
                    }
                    break;
                default:
                    throw new ArgumentException($"Unsupported filter type {filterType}.");
            }

            current.CopyTo(previousScanline);
        }

        byte[] compressed = DeflateCompress(filtered);
        byte[] zlibWrapped = WrapZlib(compressed);

        var bytes = new List<byte>(Signature);
        AppendChunk(bytes, "IHDR", Header(width, height, bitDepth: 8, colorType: colorType));
        AppendChunk(bytes, "IDAT", zlibWrapped);
        AppendChunk(bytes, "IEND", Array.Empty<byte>());
        return bytes.ToArray();
    }

    private static byte PaethPredictor(byte a, byte b, byte c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a);
        int pb = Math.Abs(p - b);
        int pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc) return a;
        if (pb <= pc) return b;
        return c;
    }

    private static byte[] DeflateCompress(byte[] raw)
    {
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            deflate.Write(raw, 0, raw.Length);
        }
        return output.ToArray();
    }

    private static byte[] WrapZlib(byte[] deflateData)
    {
        // The two bytes in front of the data (RFC 1950 section 2.2): 0x789C is divisible by 31. The checksum behind
        // the data is left out, because the decoder does not read it.
        var output = new byte[deflateData.Length + 2];
        output[0] = 0x78;
        output[1] = 0x9C;
        Buffer.BlockCopy(deflateData, 0, output, 2, deflateData.Length);
        return output;
    }

    /// <summary>
    /// A picture with this header and no pixels, for a test that ends at the header.
    /// </summary>
    public static byte[] WithHeader(int width, int height, byte bitDepth, byte colorType,
        byte compressionMethod = 0, byte filterMethod = 0, byte interlaceMethod = 0)
    {
        var bytes = new List<byte>(Signature);
        AppendChunk(bytes, "IHDR",
            Header(width, height, bitDepth, colorType, compressionMethod, filterMethod, interlaceMethod));
        AppendChunk(bytes, "IDAT", new byte[] { 0x78, 0x01 });
        AppendChunk(bytes, "IEND", Array.Empty<byte>());
        return bytes.ToArray();
    }

    public static byte[] Header(int width, int height, byte bitDepth, byte colorType,
        byte compressionMethod = 0, byte filterMethod = 0, byte interlaceMethod = 0)
    {
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), height);
        ihdr[8] = bitDepth;
        ihdr[9] = colorType;
        ihdr[10] = compressionMethod;
        ihdr[11] = filterMethod;
        ihdr[12] = interlaceMethod;
        return ihdr;
    }

    public static void AppendChunk(List<byte> bytes, string type, byte[] data)
    {
        AppendInt32BigEndian(bytes, data.Length);
        byte[] typeBytes = Encoding.ASCII.GetBytes(type);
        bytes.AddRange(typeBytes);
        bytes.AddRange(data);
        uint crc = ComputeCrc32(typeBytes, data);
        AppendInt32BigEndian(bytes, unchecked((int)crc));
    }

    public static void AppendInt32BigEndian(List<byte> bytes, int value)
    {
        bytes.Add((byte)(value >> 24));
        bytes.Add((byte)(value >> 16));
        bytes.Add((byte)(value >> 8));
        bytes.Add((byte)value);
    }

    private static readonly uint[] Crc32Table = BuildCrc32Table();

    private static uint[] BuildCrc32Table()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }
            table[n] = c;
        }
        return table;
    }

    private static uint ComputeCrc32(byte[] typeBytes, byte[] data)
    {
        uint c = 0xFFFFFFFFu;
        foreach (byte b in typeBytes) c = Crc32Table[(c ^ b) & 0xFF] ^ (c >> 8);
        foreach (byte b in data) c = Crc32Table[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }
}
