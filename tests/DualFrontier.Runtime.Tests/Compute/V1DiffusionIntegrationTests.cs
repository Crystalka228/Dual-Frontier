using DualFrontier.Core.Interop;
using DualFrontier.Runtime.Compute;
using DualFrontier.Runtime.Graphics;
using AwesomeAssertions;

namespace DualFrontier.Runtime.Tests.Compute;

/// <summary>
/// <see cref="V1DiffusionPipeline"/> through a real dispatch: the values of the field change, which a dispatch
/// that only reports success would not do.
/// </summary>
public sealed class V1DiffusionIntegrationTests : IDisposable
{
    private readonly VulkanInstance _instance;
    private readonly VulkanDevice _device;
    private readonly NativeWorld _world;

    public V1DiffusionIntegrationTests()
    {
        _instance = new VulkanInstance(enableValidation: false);
        _device = new VulkanDevice(_instance);
        _world = new NativeWorld();
    }

    public void Dispose()
    {
        _world.Dispose();
        _device.Dispose();
        _instance.Dispose();
    }

    [RequiresVulkanFact]
    public void Single_iteration_spreads_source_spike_к_neighbours()
    {
        var binding = new FieldStorageBinding(_world);
        binding.Attach(_instance, _device).Should().BeTrue();

        var field = _world.Fields.Register<float>("v1.diffusion.test", 8, 8);
        field.WriteCell(4, 4, 100f);
        for (int y = 0; y < 8; y++)
        {
            for (int x = 0; x < 8; x++)
            {
                field.SetConductivity(x, y, 0.1f);
            }
        }

        byte[] spirv = File.ReadAllBytes(Repository.Shader("diffusion.comp.spv"));
        var pipeline = new V1DiffusionPipeline(binding, "v1.diffusion.test.pipeline", spirv);
        pipeline.PipelineId.Should().BeGreaterThan(0u);

        var pc = new DiffusionPushConstants
        {
            DecayCoefficient = 0.0f,
            DeltaTime = 1.0f,
            Width = 8,
            Height = 8,
        };
        bool dispatched = pipeline.ExecuteIteration("v1.diffusion.test", pc, dispatchX: 1, dispatchY: 1);
        dispatched.Should().BeTrue("V1-5c real dispatch + fence wait completes successfully");

        // One step with D = 0.1 and dt = 1: the centre gives 0.1 * 100 to each of its four neighbours, so 60 stays
        // and each neighbour has 10.
        field.ReadCell(4, 4).Should().BeLessThan(100f, "center loses mass к neighbours");
        field.ReadCell(4, 4).Should().BeGreaterThan(0f);
        field.ReadCell(3, 4).Should().BeGreaterThan(0f, "west neighbour received flow");
        field.ReadCell(5, 4).Should().BeGreaterThan(0f, "east neighbour received flow");
        field.ReadCell(4, 3).Should().BeGreaterThan(0f, "north neighbour received flow");
        field.ReadCell(4, 5).Should().BeGreaterThan(0f, "south neighbour received flow");
        field.ReadCell(0, 0).Should().Be(0f, "corner does не receive flow в single iteration");
        field.ReadCell(7, 7).Should().Be(0f);

        // Without decay the sum stays.
        float total = 0f;
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
                total += field.ReadCell(x, y);
        total.Should().BeApproximately(100f, 0.001f, "no decay = mass conserved");
    }

    [RequiresVulkanFact]
    public void Dispatch_on_unregistered_field_returns_false()
    {
        var binding = new FieldStorageBinding(_world);
        binding.Attach(_instance, _device).Should().BeTrue();

        byte[] spirv = File.ReadAllBytes(Repository.Shader("diffusion.comp.spv"));
        var pipeline = new V1DiffusionPipeline(binding, "v1.diffusion.unreg.pipeline", spirv);

        var pc = new DiffusionPushConstants
        {
            DecayCoefficient = 0.0f, DeltaTime = 1.0f, Width = 4, Height = 4,
        };
        bool dispatched = pipeline.ExecuteIteration("not.registered.field", pc, 1, 1);
        dispatched.Should().BeFalse("dispatch against unknown field returns failure");
    }
}
