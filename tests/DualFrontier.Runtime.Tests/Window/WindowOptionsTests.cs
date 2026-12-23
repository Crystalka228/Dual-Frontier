using DualFrontier.Runtime.Window;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Runtime.Tests.Window;

public sealed class WindowOptionsTests
{
    [Fact]
    public void Defaults_are_a_1280_by_720_window()
    {
        var opts = new WindowOptions();
        opts.Title.Should().Be("Dual Frontier");
        opts.Width.Should().Be(1280);
        opts.Height.Should().Be(720);
    }

    [Fact]
    public void Init_with_record_syntax_overrides_defaults()
    {
        var opts = new WindowOptions
        {
            Title = "Smoke Test",
            Width = 800,
            Height = 600,
        };
        opts.Title.Should().Be("Smoke Test");
        opts.Width.Should().Be(800);
        opts.Height.Should().Be(600);
    }

    [Fact]
    public void Records_compare_by_value()
    {
        var a = new WindowOptions { Title = "T", Width = 100, Height = 200 };
        var b = new WindowOptions { Title = "T", Width = 100, Height = 200 };
        a.Should().Be(b);
    }
}
