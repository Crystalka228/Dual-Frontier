using System.Buffers.Binary;
using System.Text;
using AwesomeAssertions;
using DualFrontier.Runtime.Assets;
using Xunit;

namespace DualFrontier.Runtime.Tests.Assets;

public sealed class PngEncoderTests
{
    private const int Width = 37;
    private const int Height = 11;

    [Fact]
    public void An_rgba_picture_survives_the_round_trip_with_its_alpha()
    {
        byte[] pixels = Noise(Width * Height * 4);

        PngImage decoded = PngDecoder.Decode(PngEncoder.EncodeRgba8(Width, Height, pixels));

        decoded.Width.Should().Be(Width);
        decoded.Height.Should().Be(Height);
        decoded.PixelsRgba8.Should().Equal(pixels);
    }

    [Fact]
    public void An_rgb_picture_survives_the_round_trip_and_comes_back_opaque()
    {
        byte[] pixels = Noise(Width * Height * 3);

        PngImage decoded = PngDecoder.Decode(PngEncoder.EncodeRgb8(Width, Height, pixels));

        byte[] expected = new byte[Width * Height * 4];
        for (int i = 0; i < Width * Height; i++)
        {
            pixels.AsSpan(i * 3, 3).CopyTo(expected.AsSpan(i * 4));
            expected[i * 4 + 3] = 255;
        }
        decoded.Width.Should().Be(Width);
        decoded.Height.Should().Be(Height);
        decoded.PixelsRgba8.Should().Equal(expected);
    }

    [Fact]
    public void The_file_is_a_header_one_data_chunk_and_an_end()
    {
        byte[] png = PngEncoder.EncodeRgba8(Width, Height, Noise(Width * Height * 4));

        var types = new List<string>();
        int offset = 8;
        while (offset < png.Length)
        {
            types.Add(Encoding.ASCII.GetString(png, offset + 4, 4));
            offset += 12 + BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(offset));
        }

        types.Should().Equal("IHDR", "IDAT", "IEND");
        offset.Should().Be(png.Length, "nothing follows the last chunk");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void Pixels_that_do_not_fill_the_picture_exactly_are_refused(int difference)
    {
        byte[] pixels = new byte[Width * Height * 4 + difference];

        Action act = () => PngEncoder.EncodeRgba8(Width, Height, pixels);

        act.Should().Throw<ArgumentException>().WithMessage("*37x11*");
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(-1, -1)]
    public void A_picture_without_area_is_refused(int width, int height)
    {
        Action act = () => PngEncoder.EncodeRgba8(width, height, new byte[4]);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    private static byte[] Noise(int length)
    {
        byte[] bytes = new byte[length];
        new Random(12345).NextBytes(bytes);
        return bytes;
    }
}
