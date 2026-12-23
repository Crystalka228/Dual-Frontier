using AwesomeAssertions;
using DualFrontier.Core.Interop;
using DualFrontier.Runtime.Native;
using DualFrontier.Runtime.Native.Vulkan;
using DualFrontier.Runtime.Window;
using Xunit;

namespace DualFrontier.Runtime.Tests.Window;

/// <summary>What the window says when the system lacks what it needs. None of these needs a display.</summary>
public sealed class WindowRefusalTests
{
    [Fact]
    public void AMissingSystemLibrary_IsNamedWithTheWayToGetIt()
    {
        Action require = () => SystemLibrary.Require("libdf-does-not-exist.so.7", "install it");

        require.Should().Throw<CannotStartException>()
            .WithMessage(OperatingSystem.IsLinux()
                ? "this computer lacks the library libdf-does-not-exist.so.7; install it"
                : "*libdf-does-not-exist.so.7*");
    }

    [Theory]
    [InlineData("/usr/lib/libxcb.so.1: file too short")]
    [InlineData("libXau.so.6: cannot open shared object file: No such file or directory")]
    public void ALibraryThatIsThereAndDoesNotLoad_IsRefusedWithTheReason(string reason)
        => SystemLibrary.Refusal("libxcb.so.1", reason, "install it").Message.Should().Be(
            $"this system cannot load the library libxcb.so.1 ({reason}); update your system, or install the library again");

    [Fact]
    public void ALibraryThatIsThere_IsNotRefused()
        => SystemLibrary.Require(OperatingSystem.IsWindows() ? "kernel32.dll" : "libc.so.6", "install it");

    [Theory]
    [InlineData(null, "there is no display*DISPLAY is not set*; start the game from a graphical session")]
    [InlineData("", "there is no display*DISPLAY is not set*")]
    [InlineData(":77", "the display ':77' does not answer*")]
    public void WithoutADisplay_TheMessageSaysWhichOneWasAsked(string? display, string message)
        => XcbWindow.NoDisplay(display, 1).Message.Should().Match(message);

    [Fact]
    public void ADriverThatMakesNoSurface_IsRefused()
    {
        Action require = () => XcbWindow.RequireSurface(VkResult.VK_ERROR_INITIALIZATION_FAILED);

        require.Should().Throw<CannotStartException>().WithMessage("*VK_ERROR_INITIALIZATION_FAILED*; update the graphics driver*");
        XcbWindow.RequireSurface(VkResult.VK_SUCCESS);
    }
}
