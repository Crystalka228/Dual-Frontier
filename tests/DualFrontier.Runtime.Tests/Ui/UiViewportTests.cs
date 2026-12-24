using System.Numerics;
using AwesomeAssertions;
using DualFrontier.Runtime.Ui;
using Xunit;

namespace DualFrontier.Runtime.Tests.Ui;

/// <summary>Where the design lies in windows of other sizes.</summary>
public sealed class UiViewportTests
{
    [Theory]
    [InlineData(1280u, 720u, 1f, 0f, 0f)]
    [InlineData(1920u, 1080u, 1.5f, 0f, 0f)]
    [InlineData(2560u, 1440u, 2f, 0f, 0f)]
    [InlineData(1024u, 768u, 0.8f, 0f, 96f)]
    [InlineData(1720u, 720u, 1f, 220f, 0f)]
    public void The_design_is_as_large_as_fits_and_in_the_middle(
        uint width, uint height, float scale, float offsetX, float offsetY)
    {
        UiViewport viewport = UiViewport.Fit(width, height);

        viewport.Scale.Should().Be(scale);
        viewport.OffsetX.Should().Be(offsetX);
        viewport.OffsetY.Should().Be(offsetY);
    }

    [Fact]
    public void The_window_reaches_beyond_the_design()
        => UiViewport.Fit(1024, 768).Window.Should().Be(new UiRect(0f, -120f, 1280f, 960f));

    [Fact]
    public void A_pixel_is_found_again_in_the_design()
    {
        UiViewport viewport = UiViewport.Fit(1024, 768);

        viewport.ToDesign(0f, 96f).Should().Be(Vector2.Zero);
        viewport.ToDesign(1024f, 672f).Should().Be(new Vector2(1280f, 720f));
    }
}
