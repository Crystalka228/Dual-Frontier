using AwesomeAssertions;
using Xunit;

namespace DualFrontier.DevBridge.Tests.Bridge;

public sealed class DevBridgeOptionsTests
{
    [Fact]
    public void NoArgument_IsNoBridgeAndNoRefusal()
    {
        DevBridgeOptions.TryParse([], out DevBridgeOptions? options, out string? refusal).Should().BeTrue();
        options.Should().BeNull();
        refusal.Should().BeNull();
    }

    [Theory]
    [InlineData(false, false, "--dev-bridge=/run/a b=c.sock")]
    [InlineData(true, false, "--dev-bridge=/run/a b=c.sock", "--dev-bridge-paused")]
    [InlineData(true, false, "--dev-bridge-paused", "--dev-bridge=/run/a b=c.sock")]
    [InlineData(false, true, "--dev-bridge-menu", "--dev-bridge=/run/a b=c.sock")]
    [InlineData(true, true, "--dev-bridge=/run/a b=c.sock", "--dev-bridge-menu", "--dev-bridge-paused")]
    public void TheFlags_AreTakenInAnyOrder(bool paused, bool inMenu, params string[] args)
    {
        DevBridgeOptions.TryParse(args, out DevBridgeOptions? options, out _).Should().BeTrue();
        options.Should().Be(new DevBridgeOptions("/run/a b=c.sock", paused, inMenu));
    }

    [Theory]
    [InlineData("needs the path", "--dev-bridge")]
    [InlineData("has no path", "--dev-bridge=")]
    [InlineData("has no path", "--dev-bridge=  ")]
    [InlineData("'--dev-bridge-paused' does nothing without", "--dev-bridge-paused")]
    [InlineData("'--dev-bridge-menu' does nothing without", "--dev-bridge-menu")]
    [InlineData("given twice", "--dev-bridge=/a", "--dev-bridge-menu", "--dev-bridge-menu")]
    [InlineData("'--dev-bridge-pausd' is not known", "--dev-bridge=/a", "--dev-bridge-pausd")]
    [InlineData("'--dev-bridge-paused=1' is not known", "--dev-bridge=/a", "--dev-bridge-paused=1")]
    [InlineData("'fast' is not known", "fast")]
    [InlineData("given twice", "--dev-bridge=/a", "--dev-bridge=/b")]
    [InlineData("given twice", "--dev-bridge=/a", "--dev-bridge-paused", "--dev-bridge-paused")]
    public void AnUnknownOrHalfGivenFlag_IsRefusedWithASentence(string why, params string[] args)
    {
        DevBridgeOptions.TryParse(args, out DevBridgeOptions? options, out string? refusal).Should().BeFalse();
        options.Should().BeNull();
        refusal.Should().Contain(why).And.EndWith(".");
    }
}
