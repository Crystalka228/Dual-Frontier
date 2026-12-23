using System;
using System.IO;
using AwesomeAssertions;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.DevBridge.Client.Imaging;
using DualFrontier.Runtime.Assets;
using Xunit;

namespace DualFrontier.DevBridge.Client.Tests;

public sealed class ImageTests
{
    private static FrameImage Grey(int width, int height, byte value = 100)
    {
        byte[] rgb = new byte[width * height * 3];
        Array.Fill(rgb, value);
        return FrameImage.FromRgb(width, height, rgb);
    }

    private static FrameImage With(FrameImage image, int x, int y, byte r, byte g, byte b)
    {
        byte[] rgb = (byte[])image.Rgb.Clone();
        int at = (y * image.Width + x) * 3;
        (rgb[at], rgb[at + 1], rgb[at + 2]) = (r, g, b);
        return FrameImage.FromRgb(image.Width, image.Height, rgb);
    }

    [Fact]
    public void EqualPictures_DifferInNothing()
    {
        ImageComparison result = ImageComparison.Compare(Grey(4, 3), Grey(4, 3), 0);

        (result.DifferentPixels, result.GreatestDifference, result.Box).Should().Be((0L, 0, (PixelBox?)null));
        result.Matches(0).Should().BeTrue();
        result.Difference.Should().BeNull();
    }

    [Fact]
    public void APixelWithinTheTolerance_DoesNotDiffer_ButIsMeasured()
    {
        FrameImage actual = With(Grey(4, 3), 1, 1, 103, 100, 98);

        ImageComparison inside = ImageComparison.Compare(Grey(4, 3), actual, 3);
        ImageComparison outside = ImageComparison.Compare(Grey(4, 3), actual, 2);

        (inside.DifferentPixels, inside.GreatestDifference).Should().Be((0L, 3));
        (outside.DifferentPixels, outside.GreatestDifference).Should().Be((1L, 3));
    }

    [Theory]
    [InlineData(140, 100, 100)]
    [InlineData(100, 60, 100)]
    [InlineData(100, 100, 140)]
    public void ADifferenceInOneChannelAlone_Counts(byte r, byte g, byte b)
    {
        ImageComparison result = ImageComparison.Compare(Grey(2, 2), With(Grey(2, 2), 1, 0, r, g, b), 0);

        (result.DifferentPixels, result.GreatestDifference).Should().Be((1L, 40));
    }

    [Fact]
    public void DifferentPixels_AreCountedOnce_AndBoxed()
    {
        // Three channels of one pixel, one channel of another.
        FrameImage actual = With(With(Grey(10, 8), 2, 3, 0, 0, 0), 7, 6, 100, 100, 255);

        ImageComparison result = ImageComparison.Compare(Grey(10, 8), actual, 0);

        result.DifferentPixels.Should().Be(2);
        result.GreatestDifference.Should().Be(155);
        result.Box.Should().Be(new PixelBox(2, 3, 6, 4));
        result.Matches(1).Should().BeFalse();
        result.Matches(2).Should().BeTrue();
        result.Summary.Should().Contain("2 pixels").And.Contain("155").And.Contain("6x4 at 2,3");
    }

    [Fact]
    public void TheDifferencePicture_MarksTheDifferentPixelsOnADimmedReference()
    {
        FrameImage result = ImageComparison.Compare(Grey(3, 1), With(Grey(3, 1), 2, 0, 0, 0, 0), 0).Difference!;

        result.Rgb.Should().Equal(25, 25, 25, 25, 25, 25, 255, 0, 255);
    }

    [Fact]
    public void DifferentSizes_NeverMatch()
    {
        ImageComparison result = ImageComparison.Compare(Grey(3, 2), Grey(2, 3), 255);

        result.SizesDiffer.Should().BeTrue();
        result.Matches(long.MaxValue).Should().BeFalse();
        result.Summary.Should().Contain("3x2").And.Contain("2x3");
        result.Difference.Should().BeNull();
    }

    [Fact]
    public void APicture_IsAPngThatReadsBackTheSame_Opaque()
    {
        using TempDirectory directory = new();
        FrameImage image = With(Grey(5, 4), 3, 2, 1, 2, 3);

        image.SavePng(directory.File("deep/a.png"));
        FrameImage back = FrameImage.LoadPng(directory.File("deep/a.png"));

        back.Rgb.Should().Equal(image.Rgb);
        (back.Width, back.Height, back.Tick).Should().Be((5, 4, (long?)null));
        PngDecoder.DecodeFile(directory.File("deep/a.png")).PixelsRgba8[3].Should().Be(255);
        Directory.GetFiles(directory.File("deep")).Should().ContainSingle();
    }

    [Theory]
    [InlineData(0u, 1u, 4u, 4, 1u)]
    [InlineData(1u, 0u, 4u, 0, 1u)]
    [InlineData(2u, 1u, 7u, 7, 1u)]
    [InlineData(1u, 1u, 4u, 8, 1u)]
    [InlineData(1u, 1u, 4u, 4, 3u)]
    public void AHeadThatDoesNotFitItsPixels_IsRefused(uint width, uint height, uint row, int bytes, uint format)
    {
        DevBridgeFrame head = new() { Width = width, Height = height, RowBytes = row, Format = format };

        Action act = () => FrameImage.FromContract(head, new byte[bytes]);

        act.Should().Throw<InvalidDataException>();
    }
}
