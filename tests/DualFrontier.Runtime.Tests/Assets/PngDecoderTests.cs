using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using DualFrontier.Runtime.Assets;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Runtime.Tests.Assets;

/// <summary>
/// What <see cref="PngDecoder"/> takes and refuses: signature, header, checksums, and the five row filters.
/// </summary>
public sealed class PngDecoderTests
{
    [Fact]
    public void Decode_EmptyInput_Throws()
    {
        Action act = () => PngDecoder.Decode(ReadOnlySpan<byte>.Empty);
        act.Should().Throw<PngDecoderException>().WithMessage("*signature*");
    }

    [Fact]
    public void Decode_BadSignature_Throws()
    {
        byte[] bad = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
        Action act = () => PngDecoder.Decode(bad);
        act.Should().Throw<PngDecoderException>().WithMessage("*signature*");
    }

    [Fact]
    public void Decode_TruncatedAfterSignature_Throws()
    {
        Action act = () => PngDecoder.Decode(SyntheticPng.Signature);
        act.Should().Throw<PngDecoderException>().WithMessage("*IHDR*");
    }

    [Fact]
    public void Decode_MissingIhdr_Throws()
    {
        var bytes = new List<byte>(SyntheticPng.Signature);
        SyntheticPng.AppendChunk(bytes, "IEND", Array.Empty<byte>());
        Action act = () => PngDecoder.Decode(bytes.ToArray());
        act.Should().Throw<PngDecoderException>().WithMessage("*IHDR*");
    }

    [Fact]
    public void Decode_DuplicateIhdr_Throws()
    {
        var bytes = new List<byte>(SyntheticPng.Signature);
        SyntheticPng.AppendChunk(bytes, "IHDR", SyntheticPng.Header(8, 8, bitDepth: 8, colorType: 6));
        SyntheticPng.AppendChunk(bytes, "IHDR", SyntheticPng.Header(8, 8, bitDepth: 8, colorType: 6));
        SyntheticPng.AppendChunk(bytes, "IEND", Array.Empty<byte>());
        Action act = () => PngDecoder.Decode(bytes.ToArray());
        act.Should().Throw<PngDecoderException>().WithMessage("*Duplicate IHDR*");
    }

    [Fact]
    public void Decode_BitDepth16_Throws()
    {
        var bytes = SyntheticPng.WithHeader(8, 8, bitDepth: 16, colorType: 6);
        Action act = () => PngDecoder.Decode(bytes);
        act.Should().Throw<PngDecoderException>().WithMessage("*bit depth*");
    }

    [Fact]
    public void Decode_ColorType3Palette_Throws()
    {
        var bytes = SyntheticPng.WithHeader(8, 8, bitDepth: 8, colorType: 3);
        Action act = () => PngDecoder.Decode(bytes);
        act.Should().Throw<PngDecoderException>().WithMessage("*color type*");
    }

    [Fact]
    public void Decode_ColorType0Grayscale_Throws()
    {
        var bytes = SyntheticPng.WithHeader(8, 8, bitDepth: 8, colorType: 0);
        Action act = () => PngDecoder.Decode(bytes);
        act.Should().Throw<PngDecoderException>().WithMessage("*color type*");
    }

    [Fact]
    public void Decode_InterlacedPng_Throws()
    {
        var bytes = SyntheticPng.WithHeader(8, 8, bitDepth: 8, colorType: 6, interlaceMethod: 1);
        Action act = () => PngDecoder.Decode(bytes);
        act.Should().Throw<PngDecoderException>().WithMessage("*Interlaced*");
    }

    [Fact]
    public void Decode_ZeroDimensions_Throws()
    {
        var bytes = SyntheticPng.WithHeader(0, 0, bitDepth: 8, colorType: 6);
        Action act = () => PngDecoder.Decode(bytes);
        act.Should().Throw<PngDecoderException>().WithMessage("*dimensions*");
    }

    [Fact]
    public void Decode_CorruptIhdrCrc_Throws()
    {
        var bytes = new List<byte>(SyntheticPng.Signature);
        byte[] ihdrData = SyntheticPng.Header(8, 8, bitDepth: 8, colorType: 6);
        SyntheticPng.AppendInt32BigEndian(bytes, ihdrData.Length);
        bytes.AddRange(Encoding.ASCII.GetBytes("IHDR"));
        bytes.AddRange(ihdrData);
        SyntheticPng.AppendInt32BigEndian(bytes, unchecked((int)0xDEADBEEF));   // bogus CRC32
        SyntheticPng.AppendChunk(bytes, "IEND", Array.Empty<byte>());

        Action act = () => PngDecoder.Decode(bytes.ToArray());
        act.Should().Throw<PngDecoderException>().WithMessage("*CRC32 mismatch*");
    }

    [Fact]
    public void Decode_1x1Rgba_Filter0_Roundtrips()
    {
        byte[] pixels = { 200, 50, 75, 255 };
        byte[] png = SyntheticPng.Build(1, 1, colorType: 6, pixels: pixels, filterType: 0);
        PngImage decoded = PngDecoder.Decode(png);
        decoded.Width.Should().Be(1);
        decoded.Height.Should().Be(1);
        decoded.PixelsRgba8.Should().BeEquivalentTo(pixels);
    }

    [Fact]
    public void Decode_2x2Rgba_Filter0_Roundtrips()
    {
        byte[] pixels =
        {
             10,  20,  30, 255,    40,  50,  60, 255,
             70,  80,  90, 200,   100, 110, 120, 150,
        };
        byte[] png = SyntheticPng.Build(2, 2, colorType: 6, pixels: pixels, filterType: 0);
        PngImage decoded = PngDecoder.Decode(png);
        decoded.Width.Should().Be(2);
        decoded.Height.Should().Be(2);
        decoded.PixelsRgba8.Should().BeEquivalentTo(pixels);
    }

    [Fact]
    public void Decode_2x2Rgb8_Filter0_ExpandsToRgba8()
    {
        byte[] pixels =
        {
             10,  20,  30,    40,  50,  60,
             70,  80,  90,   100, 110, 120,
        };
        byte[] png = SyntheticPng.Build(2, 2, colorType: 2, pixels: pixels, filterType: 0);
        PngImage decoded = PngDecoder.Decode(png);
        decoded.PixelsRgba8.Should().HaveCount(2 * 2 * 4);
        for (int i = 0; i < 4; i++)
        {
            decoded.PixelsRgba8[i * 4 + 0].Should().Be(pixels[i * 3 + 0]);
            decoded.PixelsRgba8[i * 4 + 1].Should().Be(pixels[i * 3 + 1]);
            decoded.PixelsRgba8[i * 4 + 2].Should().Be(pixels[i * 3 + 2]);
            decoded.PixelsRgba8[i * 4 + 3].Should().Be(255);
        }
    }

    [Fact]
    public void Decode_2x2Rgba_Filter1_Sub_Roundtrips()
    {
        byte[] pixels =
        {
             10,  20,  30, 255,    40,  50,  60, 255,
             70,  80,  90, 200,   100, 110, 120, 150,
        };
        byte[] png = SyntheticPng.Build(2, 2, colorType: 6, pixels: pixels, filterType: 1);
        PngImage decoded = PngDecoder.Decode(png);
        decoded.PixelsRgba8.Should().BeEquivalentTo(pixels);
    }

    [Fact]
    public void Decode_2x2Rgba_Filter2_Up_Roundtrips()
    {
        byte[] pixels =
        {
             10,  20,  30, 255,    40,  50,  60, 255,
             70,  80,  90, 200,   100, 110, 120, 150,
        };
        byte[] png = SyntheticPng.Build(2, 2, colorType: 6, pixels: pixels, filterType: 2);
        PngImage decoded = PngDecoder.Decode(png);
        decoded.PixelsRgba8.Should().BeEquivalentTo(pixels);
    }

    [Fact]
    public void Decode_2x2Rgba_Filter3_Average_Roundtrips()
    {
        byte[] pixels =
        {
             10,  20,  30, 255,    40,  50,  60, 255,
             70,  80,  90, 200,   100, 110, 120, 150,
        };
        byte[] png = SyntheticPng.Build(2, 2, colorType: 6, pixels: pixels, filterType: 3);
        PngImage decoded = PngDecoder.Decode(png);
        decoded.PixelsRgba8.Should().BeEquivalentTo(pixels);
    }

    [Fact]
    public void Decode_2x2Rgba_Filter4_Paeth_Roundtrips()
    {
        byte[] pixels =
        {
             10,  20,  30, 255,    40,  50,  60, 255,
             70,  80,  90, 200,   100, 110, 120, 150,
        };
        byte[] png = SyntheticPng.Build(2, 2, colorType: 6, pixels: pixels, filterType: 4);
        PngImage decoded = PngDecoder.Decode(png);
        decoded.PixelsRgba8.Should().BeEquivalentTo(pixels);
    }

    [Fact]
    public void Decode_8x8Rgba_GradientPattern_Roundtrips()
    {
        byte[] pixels = new byte[8 * 8 * 4];
        for (int y = 0; y < 8; y++)
        {
            for (int x = 0; x < 8; x++)
            {
                int idx = (y * 8 + x) * 4;
                pixels[idx + 0] = (byte)(x * 32);
                pixels[idx + 1] = (byte)(y * 32);
                pixels[idx + 2] = (byte)((x + y) * 16);
                pixels[idx + 3] = 255;
            }
        }
        byte[] png = SyntheticPng.Build(8, 8, colorType: 6, pixels: pixels, filterType: 0);
        PngImage decoded = PngDecoder.Decode(png);
        decoded.Width.Should().Be(8);
        decoded.Height.Should().Be(8);
        decoded.PixelsRgba8.Should().BeEquivalentTo(pixels);
    }
}
