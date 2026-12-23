using System.Numerics;
using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Window;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Runtime.Tests;

public sealed class RuntimeCompositionTests
{
    [RequiresDisplayFact]
    public void Window_plus_VulkanInstance_compose_without_crash()
    {
        var winOpts = new WindowOptions { Title = "Compose A", Width = 400, Height = 300 };
        var queue = new InputEventQueue();
        using IWindow window = PlatformWindow.Create(winOpts, queue);
        using var instance = new VulkanInstance(enableValidation: false);
        instance.Handle.Should().NotBe(IntPtr.Zero);
        window.IsOpen.Should().BeTrue();

        // The window exposes no platform handle; that it is bound to a real one shows in the surface.
        using var surface = new VulkanSurface(instance, window);
        surface.Handle.Should().NotBe(IntPtr.Zero);
    }

    [RequiresDisplayFact]
    public void Window_plus_VulkanInstance_plus_VulkanDevice_compose_without_crash()
    {
        var winOpts = new WindowOptions { Title = "Compose B", Width = 400, Height = 300 };
        var queue = new InputEventQueue();
        using IWindow window = PlatformWindow.Create(winOpts, queue);
        using var instance = new VulkanInstance(enableValidation: false);
        using var device = new VulkanDevice(instance);
        device.Handle.Should().NotBe(IntPtr.Zero);
        device.GraphicsQueue.Should().NotBe(IntPtr.Zero);
    }

    [RequiresDisplayFact]
    public void Create_with_validation_disabled_composes_without_validation_layer()
    {
        var options = new RuntimeOptions
        {
            Window = new WindowOptions
            {
                Title = "Composition Test",
                Width = 800,
                Height = 600,
            },
            EnableValidationLayer = false,
        };

        using var runtime = Runtime.Create(options);

        runtime.Window.Should().NotBeNull();
        runtime.Window.IsOpen.Should().BeTrue();
        runtime.VulkanInstance.Should().NotBeNull();
        runtime.VulkanInstance.Handle.Should().NotBe(IntPtr.Zero);
        runtime.VulkanInstance.ValidationLayerEnabled.Should().BeFalse();
        runtime.ValidationLayer.Should().BeNull();
        runtime.VulkanDevice.Should().NotBeNull();
        runtime.VulkanDevice.Handle.Should().NotBe(IntPtr.Zero);
        runtime.VulkanDevice.GraphicsQueue.Should().NotBe(IntPtr.Zero);
        runtime.InputQueue.Should().NotBeNull();
    }

    [RequiresVulkanValidationFact]
    public void Create_with_validation_enabled_composes_validation_layer()
    {
        var options = new RuntimeOptions
        {
            Window = new WindowOptions { Title = "Validation Test", Width = 400, Height = 300 },
            EnableValidationLayer = true,
        };

        using var runtime = Runtime.Create(options);

        runtime.VulkanInstance.ValidationLayerEnabled.Should().BeTrue();
        runtime.ValidationLayer.Should().NotBeNull();
        runtime.ValidationLayer!.Log.ErrorCount.Should().Be(0);
    }

    [RequiresDisplayFact]
    public void Dispose_idempotent_safe_to_call_twice()
    {
        var options = new RuntimeOptions
        {
            Window = new WindowOptions { Title = "Dispose Test", Width = 400, Height = 300 },
            EnableValidationLayer = false,
        };

        var runtime = Runtime.Create(options);
        runtime.Dispose();
        var act = () => runtime.Dispose();
        act.Should().NotThrow();
    }

    [RequiresDisplayFact]
    public void Consecutive_frames_may_record_the_same_swapchain_image_index()
    {
        // A mailbox present can release an image at once, so the next acquire may return the index
        // just used. A guard that compared indices would refuse this legal frame.
        var options = new RuntimeOptions
        {
            Window = new WindowOptions { Title = "Ring reuse", Width = 400, Height = 300 },
            EnableValidationLayer = false,
        };
        using var runtime = Runtime.Create(options);

        VulkanCommandBuffer commandBuffer = runtime.GraphicsCommandPool.AllocateBuffer();
        var noSprites = new List<global::DualFrontier.Runtime.Sprite.Sprite>();
        var clearColor = new Vector4(0f, 0f, 0f, 1f);

        RecordOneFrame(runtime, commandBuffer, noSprites, clearColor);

        Action act = () => RecordOneFrame(runtime, commandBuffer, noSprites, clearColor);
        act.Should().NotThrow(
            "the same swapchain image index may be acquired on consecutive frames, and each " +
            "recording is a complete batch the caller submits");
    }

    [RequiresDisplayFact]
    public void Recreating_the_swapchain_does_not_break_sprite_recording()
    {
        // A recreated swapchain restarts its image indices, so the index repeats here too.
        var options = new RuntimeOptions
        {
            Window = new WindowOptions { Title = "Ring recreate", Width = 400, Height = 300 },
            EnableValidationLayer = false,
        };
        using var runtime = Runtime.Create(options);

        VulkanCommandBuffer commandBuffer = runtime.GraphicsCommandPool.AllocateBuffer();
        var noSprites = new List<global::DualFrontier.Runtime.Sprite.Sprite>();
        var clearColor = new Vector4(0f, 0f, 0f, 1f);

        RecordOneFrame(runtime, commandBuffer, noSprites, clearColor);

        runtime.VulkanDevice.WaitIdle();
        runtime.Swapchain.Recreate(320, 240);
        runtime.RecreateFramebuffersForSwapchain();

        Action act = () => RecordOneFrame(runtime, commandBuffer, noSprites, clearColor);
        act.Should().NotThrow("a swapchain recreate restarts acquire at image 0");
    }

    [RequiresDisplayFact]
    public void Recording_an_image_index_over_an_unsubmitted_batch_throws()
    {
        var options = new RuntimeOptions
        {
            Window = new WindowOptions { Title = "Ring overwrite", Width = 400, Height = 300 },
            EnableValidationLayer = false,
        };
        using var runtime = Runtime.Create(options);

        VulkanCommandBuffer first = runtime.GraphicsCommandPool.AllocateBuffer();
        VulkanCommandBuffer second = runtime.GraphicsCommandPool.AllocateBuffer();
        var noSprites = new List<global::DualFrontier.Runtime.Sprite.Sprite>();
        var clearColor = new Vector4(0f, 0f, 0f, 1f);

        RecordOneFrame(runtime, first, noSprites, clearColor);

        Action act = () => RecordOneFrame(runtime, second, noSprites, clearColor);
        act.Should().Throw<InvalidOperationException>(
            "the first batch would be drawn from the second batch's vertices");
    }

    private static void RecordOneFrame(
        Runtime runtime,
        VulkanCommandBuffer commandBuffer,
        List<global::DualFrontier.Runtime.Sprite.Sprite> sprites,
        Vector4 clearColor)
    {
        commandBuffer.Reset();
        commandBuffer.Begin();
        runtime.RecordSpritesFrame(commandBuffer, imageIndex: 0, sprites, Matrix4x4.Identity, clearColor);
        commandBuffer.End();
    }
}
