using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Window;
using AwesomeAssertions;

namespace DualFrontier.Runtime.Tests.Graphics;

/// <summary>The smallest graphics pipeline, a triangle over the whole window, is built on a real device.</summary>
public sealed class VulkanGraphicsPipelineTests : IDisposable
{
    private readonly IWindow _window;
    private readonly VulkanInstance _instance;
    private readonly VulkanDevice _device;
    private readonly VulkanSurface _surface;
    private readonly VulkanSwapchain _swapchain;
    private readonly VulkanRenderPass _renderPass;

    public VulkanGraphicsPipelineTests()
    {
        var opts = new WindowOptions { Title = "GfxPipeline", Width = 640, Height = 480 };
        var queue = new InputEventQueue();
        _window = PlatformWindow.Create(opts, queue);
        _instance = new VulkanInstance(enableValidation: false);
        _device = new VulkanDevice(_instance);
        _surface = new VulkanSurface(_instance, _window);
        _swapchain = new VulkanSwapchain(_device, _surface, 640, 480);
        _renderPass = new VulkanRenderPass(_device, _swapchain.Format);
    }

    public void Dispose()
    {
        _renderPass.Dispose();
        _swapchain.Dispose();
        _surface.Dispose();
        _device.Dispose();
        _instance.Dispose();
        _window.Dispose();
    }

    [RequiresDisplayFact]
    public void PipelineLayout_empty_constructs_non_zero()
    {
        using var layout = new VulkanPipelineLayout(_device);
        layout.Handle.Should().NotBe(IntPtr.Zero);
    }

    [RequiresDisplayFact]
    public void GraphicsPipeline_clearcolor_constructs_successfully()
    {
        using var layout = new VulkanPipelineLayout(_device);
        using var vert = VulkanShaderModule.LoadFromFile(_device, Repository.Shader("clearcolor.vert.spv"));
        using var frag = VulkanShaderModule.LoadFromFile(_device, Repository.Shader("clearcolor.frag.spv"));
        using var pipeline = new VulkanGraphicsPipeline(_device, layout, _renderPass, vert, frag);
        pipeline.Handle.Should().NotBe(IntPtr.Zero);
    }
}
