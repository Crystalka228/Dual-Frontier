using AwesomeAssertions;
using DualFrontier.Core.Interop;
using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Native.Vulkan;
using Xunit;

namespace DualFrontier.Runtime.Tests.Graphics;

/// <summary>
/// What the machine can fail at before anything is drawn: the loader, the driver, the device and its tier
/// (K-L19), and the window. The answers of Vulkan are given here, because no test machine gives the bad ones.
/// </summary>
public sealed class HardwareCapabilityCheckTests
{
    private const uint Version12 = (1u << 22) | (2u << 12) | 250;
    private const uint Version13 = VkConstants.VK_API_VERSION_1_3;

    [Fact]
    public void ADeviceBelowTheTier_IsRefusedByItsOwnVersion()
    {
        // The loader that lists such a device can be of any version, and the instance was asked for 1.3.
        Action verify = () => HardwareCapabilityCheck.Verify(Device("Old GPU", Version12));

        verify.Should().Throw<HardwareCapabilityException>()
            .WithMessage("the graphics device 'Old GPU' offers Vulkan 1.2 and the game needs Vulkan 1.3; update its driver*");
    }

    [Fact]
    public void ADeviceWithoutAComputeQueue_IsRefused()
    {
        Action verify = () => HardwareCapabilityCheck.Verify(Device("Test GPU", Version13, compute: false));

        verify.Should().Throw<HardwareCapabilityException>()
            .WithMessage("the graphics device 'Test GPU' has no compute queue*; use a graphics card*");
    }

    [Fact]
    public void ADeviceOfTheTier_Passes()
    {
        Action verify = () => HardwareCapabilityCheck.Verify(Device("Test GPU", Version13));

        verify.Should().NotThrow();
    }

    [Fact]
    public void AnOldLoader_IsRefused_AndOneOfTheRightVersionIsNot()
    {
        Action old = () => VulkanInstance.VerifyLoaderVersion(VkConstants.VK_API_VERSION_1_0);
        Action right = () => VulkanInstance.VerifyLoaderVersion(VkConstants.VK_API_VERSION_1_3);

        old.Should().Throw<CannotStartException>()
            .WithMessage("the Vulkan of this computer is 1.0 and the game needs 1.3; install or update the driver*");
        right.Should().NotThrow();
    }

    [Theory]
    [InlineData((int)VkResult.VK_ERROR_INCOMPATIBLE_DRIVER, false, "this computer has no Vulkan driver*")]
    [InlineData((int)VkResult.VK_ERROR_EXTENSION_NOT_PRESENT, false, "*cannot draw into a window*")]
    [InlineData((int)VkResult.VK_ERROR_LAYER_NOT_PRESENT, true, "this debug build*validation layer*")]
    [InlineData((int)VkResult.VK_ERROR_INITIALIZATION_FAILED, false, "Vulkan does not start*VK_ERROR_INITIALIZATION_FAILED*")]
    public void AFailedInstance_IsSaidInWordsForAPlayer(int result, bool validation, string message)
        => VulkanInstance.Refusal((VkResult)result, validation).Message.Should().Match(message);

    [Fact]
    public void WithoutADeviceThatCanDraw_NoneIsChosen()
    {
        Action none = () => VulkanDevice.Choose([]);
        Action computeOnly = () => VulkanDevice.Choose([Device("Accelerator", Version12, graphics: false)]);

        none.Should().Throw<CannotStartException>().WithMessage("this computer has no graphics device*; install*");
        computeOnly.Should().Throw<CannotStartException>().WithMessage("no Vulkan device of this computer can draw*");
    }

    /// <summary>
    /// Every rule of the order against the next one, with the driver naming the loser first. A driver that
    /// draws on the processor must not win over an old card: the game would run, slowly, and nobody would
    /// be told to update the driver.
    /// </summary>
    [Theory]
    [InlineData(PhysicalDeviceType.Other, Version12, PhysicalDeviceType.Cpu, Version13)]
    [InlineData(PhysicalDeviceType.VirtualGpu, Version13, PhysicalDeviceType.DiscreteGpu, Version12)]
    [InlineData(PhysicalDeviceType.DiscreteGpu, Version13, PhysicalDeviceType.IntegratedGpu, Version13)]
    [InlineData(PhysicalDeviceType.IntegratedGpu, Version13, PhysicalDeviceType.VirtualGpu, Version13)]
    [InlineData(PhysicalDeviceType.VirtualGpu, Version13, PhysicalDeviceType.Other, Version13)]
    [InlineData(PhysicalDeviceType.DiscreteGpu, Version12, PhysicalDeviceType.IntegratedGpu, Version12)]
    public void EachRuleOfTheOrder_WinsOverTheNext(
        PhysicalDeviceType winner, uint winnersVersion, PhysicalDeviceType loser, uint losersVersion)
    {
        PhysicalDeviceInfo first = Device("Loser", losersVersion) with { DeviceType = loser };
        PhysicalDeviceInfo second = Device("Winner", winnersVersion) with { DeviceType = winner };

        VulkanDevice.Choose([first, second]).Should().BeSameAs(second);
        VulkanDevice.Choose([second, first]).Should().BeSameAs(second);
    }

    [Fact]
    public void AmongEquals_TheOrderOfTheDriverDecides()
    {
        PhysicalDeviceInfo first = Device("First", Version13);

        VulkanDevice.Choose([first, Device("Second", Version13)]).Should().BeSameAs(first);
    }

    [Fact]
    public void ADriverOnTheProcessor_IsChosenWhenNoHardwareCanDraw()
    {
        PhysicalDeviceInfo processor = Device("llvmpipe", Version13) with { DeviceType = PhysicalDeviceType.Cpu };

        VulkanDevice.Choose([Discrete(Device("Accelerator", Version13, graphics: false)), processor])
            .Should().BeSameAs(processor);
    }

    [Fact]
    public void AVersionWithoutAComputeQueue_IsBelowTheTierInTheOrderToo()
    {
        PhysicalDeviceInfo integrated = Device("Integrated", Version13);

        VulkanDevice.Choose([Discrete(Device("Draws only", Version13, compute: false)), integrated])
            .Should().BeSameAs(integrated);
    }

    [Fact]
    public void WhenNoDeviceMeetsTheTier_TheRefusalNamesTheOneThatWasChosen()
    {
        PhysicalDeviceInfo chosen = VulkanDevice.Choose(
            [Device("Integrated", Version12), Discrete(Device("Old card", Version12))]);

        Action verify = () => HardwareCapabilityCheck.Verify(chosen);

        verify.Should().Throw<HardwareCapabilityException>().WithMessage("the graphics device 'Old card'*");
    }

    [Theory]
    [InlineData((int)VkResult.VK_SUCCESS, 0u, "*queue family 3 cannot present*")]
    [InlineData((int)VkResult.VK_ERROR_INITIALIZATION_FAILED, 1u, "*VK_ERROR_INITIALIZATION_FAILED*")]
    public void ADriverThatCannotPresentToTheWindow_IsRefused(int result, uint supported, string message)
    {
        Action verify = () => HardwareCapabilityCheck.VerifyPresentSupport((VkResult)result, supported, 3);

        verify.Should().Throw<CannotStartException>().WithMessage(message);
        HardwareCapabilityCheck.VerifyPresentSupport(VkResult.VK_SUCCESS, 1, 3);
    }

    [RequiresVulkanFact]
    public void TheDeviceOfThisMachine_Passes()
    {
        using var instance = new VulkanInstance(enableValidation: false);
        using var device = new VulkanDevice(instance);

        Action verify = () => HardwareCapabilityCheck.Verify(device);

        verify.Should().NotThrow();
    }

    private static PhysicalDeviceInfo Discrete(PhysicalDeviceInfo device)
        => device with { DeviceType = PhysicalDeviceType.DiscreteGpu };

    private static PhysicalDeviceInfo Device(
        string name, uint version, bool graphics = true, bool compute = true) => new(
        Handle: 1,
        DeviceName: name,
        DeviceType: PhysicalDeviceType.IntegratedGpu,
        VendorId: 0,
        DeviceId: 0,
        ApiVersion: version,
        DriverVersion: 0,
        QueueFamilies:
        [
            new QueueFamilyInfo(
                Index: 0, QueueCount: 1, SupportsGraphics: graphics, SupportsCompute: compute,
                SupportsTransfer: true, SupportsSparseBinding: false),
        ]);
}
