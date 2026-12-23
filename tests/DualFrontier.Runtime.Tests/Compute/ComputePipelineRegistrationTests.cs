using DualFrontier.Runtime.Compute;
using DualFrontier.Runtime.Graphics;
using AwesomeAssertions;

namespace DualFrontier.Runtime.Tests.Compute;

/// <summary>A compute pipeline is registered on a real device, and a dispatch returns after its fence.</summary>
public sealed class ComputePipelineRegistrationTests : IDisposable
{
    private readonly VulkanInstance _instance;
    private readonly VulkanDevice _device;
    private readonly VulkanCommandPool _computePool;

    public ComputePipelineRegistrationTests()
    {
        _instance = new VulkanInstance(enableValidation: false);
        _device = new VulkanDevice(_instance);
        _computePool = new VulkanCommandPool(_device, _device.AsyncComputeQueueFamilyIndex!.Value);
    }

    public void Dispose()
    {
        _computePool.Dispose();
        _device.Dispose();
        _instance.Dispose();
    }

    [RequiresVulkanFact]
    public void Noop_pipeline_register_and_dispatch_round_trip()
    {
        using var registry = new ComputePipelineRegistry(_device);
        using var module = VulkanShaderModule.LoadFromFile(_device, Repository.Shader("noop.comp.spv"));

        VulkanComputePipeline pipeline = registry.Register("noop", module, Array.Empty<ComputeDescriptorBinding>());
        pipeline.Handle.Should().NotBe(IntPtr.Zero);
        registry.Count.Should().Be(1);
        registry.Get("noop").Should().BeSameAs(pipeline);

        using var dispatch = new ComputeDispatch(_device, _computePool);
        dispatch.ExecuteSync(pipeline, x: 1, y: 1, z: 1);
        // The dispatch waits for its fence, so coming back without a throw is the answer.
    }

    [RequiresVulkanFact]
    public void Duplicate_registration_throws()
    {
        using var registry = new ComputePipelineRegistry(_device);
        using var module = VulkanShaderModule.LoadFromFile(_device, Repository.Shader("noop.comp.spv"));
        registry.Register("noop", module, Array.Empty<ComputeDescriptorBinding>());

        Action act = () => registry.Register("noop", module, Array.Empty<ComputeDescriptorBinding>());
        act.Should().Throw<InvalidOperationException>().WithMessage("*already registered*");
    }

    [RequiresVulkanFact]
    public void Unknown_pipeline_lookup_returns_null()
    {
        using var registry = new ComputePipelineRegistry(_device);
        registry.Get("does_not_exist").Should().BeNull();
    }
}
