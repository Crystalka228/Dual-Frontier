using AwesomeAssertions;
using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Native.Vulkan;
using Xunit;

namespace DualFrontier.Runtime.Tests.Graphics;

/// <summary>
/// The device-loss route: the classifier (<see cref="DeviceLost.ThrowIfLost"/>), the render-loop
/// boundary (<see cref="DeviceLossBoundary.RunGuarded"/>), what an idle wait does with each result
/// and which of those rules each wait of <see cref="VulkanDevice"/> applies. The boundary gets an
/// injected recorder; its production default, which ends the process, is not run here.
/// </summary>
public sealed class DeviceLostTests
{
    // VkResult is internal (visible here via InternalsVisibleTo), but a public xUnit test method
    // cannot expose it in its signature (CS0051) -- so pass the raw int and cast inside.
    [Theory]
    [InlineData((int)VkResult.VK_ERROR_DEVICE_LOST, true)]
    [InlineData((int)VkResult.VK_SUCCESS, false)]
    [InlineData((int)VkResult.VK_ERROR_OUT_OF_DATE_KHR, false)]
    [InlineData((int)VkResult.VK_SUBOPTIMAL_KHR, false)]
    [InlineData((int)VkResult.VK_ERROR_OUT_OF_DEVICE_MEMORY, false)]
    public void ThrowIfLost_ThrowsOnlyForDeviceLost(int rawResult, bool shouldThrow)
    {
        var result = (VkResult)rawResult;
        var act = () => DeviceLost.ThrowIfLost(result, new DeviceLostContext(VulkanCall.QueueSubmit));

        if (shouldThrow)
        {
            act.Should().Throw<DeviceLostException>()
                .Which.Context.Call.Should().Be(VulkanCall.QueueSubmit);
        }
        else
        {
            act.Should().NotThrow("only VK_ERROR_DEVICE_LOST is classified; every other result keeps its site's generic handling");
        }
    }

    [Fact]
    public void ThrowIfLost_CarriesTheThrowSiteContext()
    {
        var context = new DeviceLostContext(VulkanCall.QueuePresent, 1280, 720, 3);

        var act = () => DeviceLost.ThrowIfLost(VkResult.VK_ERROR_DEVICE_LOST, context);

        act.Should().Throw<DeviceLostException>().Which.Context.Should().Be(context);
    }

    [Theory]
    [InlineData((int)VkResult.VK_ERROR_OUT_OF_HOST_MEMORY)]
    [InlineData((int)VkResult.VK_ERROR_OUT_OF_DEVICE_MEMORY)]
    public void A_failed_idle_wait_throws_outside_teardown_and_is_reported_in_it(int rawResult)
    {
        var result = (VkResult)rawResult;
        var log = new StringWriter();

        Action quiesce = () => VulkanDevice.ThrowUnlessIdle(result);
        Action teardown = () => VulkanDevice.ReportUnlessIdle(result, log.WriteLine);

        quiesce.Should().Throw<InvalidOperationException>().WithMessage($"*{result}*");
        teardown.Should().NotThrow();
        log.ToString().Should().Contain(result.ToString());
    }

    [Fact]
    public void Device_loss_throws_from_both_idle_waits()
    {
        var log = new StringWriter();

        Action quiesce = () => VulkanDevice.ThrowUnlessIdle(VkResult.VK_ERROR_DEVICE_LOST);
        Action teardown = () => VulkanDevice.ReportUnlessIdle(VkResult.VK_ERROR_DEVICE_LOST, log.WriteLine);

        quiesce.Should().Throw<DeviceLostException>().Which.Context.Call.Should().Be(VulkanCall.DeviceWaitIdle);
        teardown.Should().Throw<DeviceLostException>().Which.Context.Call.Should().Be(VulkanCall.DeviceWaitIdle);
    }

    // The static rules above say nothing of which one a wait applies, so the result of the
    // driver's wait is put behind a real device.
    [RequiresVulkanFact]
    public void A_failed_wait_throws_from_WaitIdle_and_not_from_the_teardown_wait()
    {
        using var instance = new VulkanInstance(enableValidation: false);
        using var device = new VulkanDevice(instance);
        device.DeviceWaitIdle = _ => VkResult.VK_ERROR_OUT_OF_HOST_MEMORY;

        Action quiesce = device.WaitIdle;
        Action teardown = device.WaitIdleForTeardown;

        quiesce.Should().Throw<InvalidOperationException>()
            .WithMessage($"*{VkResult.VK_ERROR_OUT_OF_HOST_MEMORY}*");
        teardown.Should().NotThrow();
    }

    [Fact]
    public void A_successful_idle_wait_is_silent()
    {
        var log = new StringWriter();

        VulkanDevice.ThrowUnlessIdle(VkResult.VK_SUCCESS);
        VulkanDevice.ReportUnlessIdle(VkResult.VK_SUCCESS, log.WriteLine);

        log.ToString().Should().BeEmpty();
    }

    [Fact]
    public void RunGuarded_OnDeviceLost_InvokesRecorderWithDiagnostic_WithoutFailFast()
    {
        DeviceLostDiagnostic? recorded = null;
        var boundary = new DeviceLossBoundary(onDeviceLost: d => recorded = d);

        boundary.RunGuarded(
            frameIndex: 42,
            frame: () => throw new DeviceLostException(
                new DeviceLostContext(VulkanCall.QueuePresent, 800, 600, 2)));

        // The throw site knows the call and the swapchain, the loop knows the frame index.
        recorded.Should().NotBeNull();
        recorded!.Context.Call.Should().Be(VulkanCall.QueuePresent);
        recorded.FrameIndex.Should().Be(42);
        recorded.Describe().Should()
            .Contain("DEVICE LOST").And
            .Contain("frame 42").And
            .Contain("QueuePresent").And
            .Contain("800x600").And
            .Contain("WITHOUT device");
    }

    [Fact]
    public void RunGuarded_HappyPath_RunsFrame_AndNeverRecords()
    {
        var ran = false;
        DeviceLostDiagnostic? recorded = null;
        var boundary = new DeviceLossBoundary(onDeviceLost: d => recorded = d);

        boundary.RunGuarded(frameIndex: 0, frame: () => ran = true);

        ran.Should().BeTrue();
        recorded.Should().BeNull("a clean frame never routes to the device-loss handler");
    }

    [Fact]
    public void RunGuarded_NonDeviceLostException_Propagates_AndDoesNotRecord()
    {
        DeviceLostDiagnostic? recorded = null;
        var boundary = new DeviceLossBoundary(onDeviceLost: d => recorded = d);

        var act = () => boundary.RunGuarded(
            frameIndex: 1,
            frame: () => throw new InvalidOperationException("vkQueueSubmit failed: VK_ERROR_UNKNOWN"));

        act.Should().Throw<InvalidOperationException>("only device-lost is caught at this boundary");
        recorded.Should().BeNull();
    }

    [Fact]
    public void RunGuarded_NullFrame_Throws()
    {
        var boundary = new DeviceLossBoundary();

        var act = () => boundary.RunGuarded(0, null!);

        act.Should().Throw<ArgumentNullException>();
    }
}
