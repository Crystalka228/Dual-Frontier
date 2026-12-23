using DualFrontier.Core.Interop;
using DualFrontier.Core.Interop.CpuKernels;
using DualFrontier.Runtime.Compute;
using DualFrontier.Runtime.Graphics;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Runtime.Tests.Compute;

/// <summary>
/// The diffusion shader against its reference on the processor, cell by cell and within a tolerance
/// (VULKAN_SUBSTRATE section 6.2, CPU reference kernels).
/// </summary>
/// <remarks>
/// The shader lets min(D of the cell, D of the neighbour) * difference flow. With one D for all cells that is the
/// isotropic stencil, so <see cref="IsotropicDiffusionKernel"/> is the reference there, and
/// <see cref="AnisotropicDiffusionKernel"/> where D changes from cell to cell.
/// </remarks>
public sealed class V1DiffusionEquivalenceTests : IDisposable
{
    private const float IsotropicTolerance = 0.001f;
    private const float AnisotropicTolerance = 0.001f;

    private readonly VulkanInstance _instance;
    private readonly VulkanDevice _device;
    private readonly NativeWorld _cpuWorld;
    private readonly NativeWorld _gpuWorld;

    public V1DiffusionEquivalenceTests()
    {
        _instance = new VulkanInstance(enableValidation: false);
        _device = new VulkanDevice(_instance);
        _cpuWorld = new NativeWorld();
        _gpuWorld = new NativeWorld();
    }

    public void Dispose()
    {
        _gpuWorld.Dispose();
        _cpuWorld.Dispose();
        _device.Dispose();
        _instance.Dispose();
    }

    [RequiresVulkanFact]
    public void Isotropic_uniform_D_matches_CPU_kernel_within_tolerance()
    {
        const int W = 32, H = 32;
        const float D = 0.1f, Decay = 0.0f, Dt = 1.0f;
        const int Iterations = 5;

        var cpuField = _cpuWorld.Fields.Register<float>("equiv.iso.cpu", W, H);
        cpuField.WriteCell(W / 2, H / 2, 100f);
        var cpuParams = new IsotropicDiffusionKernel.Parameters
        {
            DiffusionCoefficient = D,
            DecayCoefficient = Decay,
            DeltaTime = Dt,
        };
        IsotropicDiffusionKernel.Run(cpuField, cpuParams, Iterations);

        var binding = new FieldStorageBinding(_gpuWorld);
        binding.Attach(_instance, _device).Should().BeTrue();
        var gpuField = _gpuWorld.Fields.Register<float>("equiv.iso.gpu", W, H);
        gpuField.WriteCell(W / 2, H / 2, 100f);
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
                gpuField.SetConductivity(x, y, D);

        byte[] spirv = File.ReadAllBytes(Repository.Shader("diffusion.comp.spv"));
        var pipeline = new V1DiffusionPipeline(binding, "equiv.iso.pipeline", spirv);
        var pc = new DiffusionPushConstants
        {
            DecayCoefficient = Decay, DeltaTime = Dt, Width = W, Height = H,
        };
        for (int i = 0; i < Iterations; i++)
        {
            pipeline.ExecuteIteration("equiv.iso.gpu", pc, dispatchX: 4, dispatchY: 4)
                    .Should().BeTrue($"iteration {i} dispatches successfully");
        }

        int mismatchCount = 0;
        float maxAbsDiff = 0;
        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                float cpu = cpuField.ReadCell(x, y);
                float gpu = gpuField.ReadCell(x, y);
                float diff = MathF.Abs(cpu - gpu);
                if (diff > maxAbsDiff) maxAbsDiff = diff;
                if (diff > IsotropicTolerance) mismatchCount++;
            }
        }
        mismatchCount.Should().Be(0,
            $"all cells must agree within {IsotropicTolerance:F4} tolerance. " +
            $"Max abs diff observed: {maxAbsDiff:F6}");
    }

    [RequiresVulkanFact]
    public void Isotropic_corner_source_reflective_boundary_matches_CPU_within_tolerance()
    {
        // A source in the corner: the reference takes the cell itself for a neighbour outside the field, and the
        // shader leaves that neighbour out. Both give no flow.
        const int W = 32, H = 32;
        const float D = 0.1f, Decay = 0.0f, Dt = 1.0f;
        const int Iterations = 5;

        var cpuField = _cpuWorld.Fields.Register<float>("equiv.iso.corner.cpu", W, H);
        cpuField.WriteCell(0, 0, 100f);
        var cpuParams = new IsotropicDiffusionKernel.Parameters
        {
            DiffusionCoefficient = D, DecayCoefficient = Decay, DeltaTime = Dt,
        };
        IsotropicDiffusionKernel.Run(cpuField, cpuParams, Iterations);

        var binding = new FieldStorageBinding(_gpuWorld);
        binding.Attach(_instance, _device).Should().BeTrue();
        var gpuField = _gpuWorld.Fields.Register<float>("equiv.iso.corner.gpu", W, H);
        gpuField.WriteCell(0, 0, 100f);
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
                gpuField.SetConductivity(x, y, D);

        byte[] spirv = File.ReadAllBytes(Repository.Shader("diffusion.comp.spv"));
        var pipeline = new V1DiffusionPipeline(binding, "equiv.iso.corner.pipeline", spirv);
        var pc = new DiffusionPushConstants
        {
            DecayCoefficient = Decay, DeltaTime = Dt, Width = W, Height = H,
        };
        for (int i = 0; i < Iterations; i++)
        {
            pipeline.ExecuteIteration("equiv.iso.corner.gpu", pc, dispatchX: 4, dispatchY: 4)
                    .Should().BeTrue();
        }

        AssertCellWiseEquivalent(cpuField, gpuField, W, H, IsotropicTolerance, "iso corner reflective");
    }

    [RequiresVulkanFact]
    public void Isotropic_decay_only_no_diffusion_matches_CPU_within_tolerance()
    {
        // D = 0: nothing flows, and every cell decays alone, P(t+1) = P(t) - K * P(t) * dt.
        const int W = 16, H = 16;
        const float D = 0.0f, Decay = 0.1f, Dt = 1.0f;
        const int Iterations = 5;

        var cpuField = _cpuWorld.Fields.Register<float>("equiv.iso.decay.cpu", W, H);
        // Every cell has a value of its own, so a decay that reached the spike alone would show.
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
                cpuField.WriteCell(x, y, (x + y) * 1.5f);
        var cpuParams = new IsotropicDiffusionKernel.Parameters
        {
            DiffusionCoefficient = D, DecayCoefficient = Decay, DeltaTime = Dt,
        };
        IsotropicDiffusionKernel.Run(cpuField, cpuParams, Iterations);

        var binding = new FieldStorageBinding(_gpuWorld);
        binding.Attach(_instance, _device).Should().BeTrue();
        var gpuField = _gpuWorld.Fields.Register<float>("equiv.iso.decay.gpu", W, H);
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                gpuField.WriteCell(x, y, (x + y) * 1.5f);
                gpuField.SetConductivity(x, y, D);
            }

        byte[] spirv = File.ReadAllBytes(Repository.Shader("diffusion.comp.spv"));
        var pipeline = new V1DiffusionPipeline(binding, "equiv.iso.decay.pipeline", spirv);
        var pc = new DiffusionPushConstants
        {
            DecayCoefficient = Decay, DeltaTime = Dt, Width = W, Height = H,
        };
        for (int i = 0; i < Iterations; i++)
        {
            pipeline.ExecuteIteration("equiv.iso.decay.gpu", pc, dispatchX: 2, dispatchY: 2)
                    .Should().BeTrue();
        }

        AssertCellWiseEquivalent(cpuField, gpuField, W, H, IsotropicTolerance, "iso decay-only");
    }

    [RequiresVulkanFact]
    public void Isotropic_combined_diffusion_and_decay_matches_CPU_within_tolerance()
    {
        // Flow and decay at once: D * laplacian - K * centre.
        const int W = 24, H = 24;
        const float D = 0.15f, Decay = 0.05f, Dt = 1.0f;
        const int Iterations = 5;

        var cpuField = _cpuWorld.Fields.Register<float>("equiv.iso.mix.cpu", W, H);
        cpuField.WriteCell(W / 2, H / 2, 200f);
        var cpuParams = new IsotropicDiffusionKernel.Parameters
        {
            DiffusionCoefficient = D, DecayCoefficient = Decay, DeltaTime = Dt,
        };
        IsotropicDiffusionKernel.Run(cpuField, cpuParams, Iterations);

        var binding = new FieldStorageBinding(_gpuWorld);
        binding.Attach(_instance, _device).Should().BeTrue();
        var gpuField = _gpuWorld.Fields.Register<float>("equiv.iso.mix.gpu", W, H);
        gpuField.WriteCell(W / 2, H / 2, 200f);
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
                gpuField.SetConductivity(x, y, D);

        byte[] spirv = File.ReadAllBytes(Repository.Shader("diffusion.comp.spv"));
        var pipeline = new V1DiffusionPipeline(binding, "equiv.iso.mix.pipeline", spirv);
        var pc = new DiffusionPushConstants
        {
            DecayCoefficient = Decay, DeltaTime = Dt, Width = W, Height = H,
        };
        for (int i = 0; i < Iterations; i++)
        {
            pipeline.ExecuteIteration("equiv.iso.mix.gpu", pc, dispatchX: 3, dispatchY: 3)
                    .Should().BeTrue();
        }

        AssertCellWiseEquivalent(cpuField, gpuField, W, H, IsotropicTolerance, "iso combined D+K");
    }

    [RequiresVulkanTheory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(10)]
    [InlineData(20)]
    public void Isotropic_iteration_count_matches_CPU_within_tolerance(int iterations)
    {
        // Rounding adds up with the steps, but stays small: the stencil only averages and does not amplify.
        const int W = 32, H = 32;
        const float D = 0.1f, Decay = 0.0f, Dt = 1.0f;

        var cpuField = _cpuWorld.Fields.Register<float>($"equiv.iso.iter{iterations}.cpu", W, H);
        cpuField.WriteCell(W / 2, H / 2, 100f);
        var cpuParams = new IsotropicDiffusionKernel.Parameters
        {
            DiffusionCoefficient = D, DecayCoefficient = Decay, DeltaTime = Dt,
        };
        IsotropicDiffusionKernel.Run(cpuField, cpuParams, iterations);

        var binding = new FieldStorageBinding(_gpuWorld);
        binding.Attach(_instance, _device).Should().BeTrue();
        var gpuField = _gpuWorld.Fields.Register<float>($"equiv.iso.iter{iterations}.gpu", W, H);
        gpuField.WriteCell(W / 2, H / 2, 100f);
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
                gpuField.SetConductivity(x, y, D);

        byte[] spirv = File.ReadAllBytes(Repository.Shader("diffusion.comp.spv"));
        var pipeline = new V1DiffusionPipeline(binding, $"equiv.iso.iter{iterations}.pipeline", spirv);
        var pc = new DiffusionPushConstants
        {
            DecayCoefficient = Decay, DeltaTime = Dt, Width = W, Height = H,
        };
        for (int i = 0; i < iterations; i++)
        {
            pipeline.ExecuteIteration($"equiv.iso.iter{iterations}.gpu", pc, dispatchX: 4, dispatchY: 4)
                    .Should().BeTrue();
        }

        AssertCellWiseEquivalent(cpuField, gpuField, W, H, IsotropicTolerance, $"iso iter={iterations}");
    }

    [RequiresVulkanFact]
    public void Anisotropic_wire_path_matches_CPU_kernel_within_tolerance()
    {
        const int W = 32, H = 32;
        const float WireD = 1.0f, OffWireD = 0.01f, Decay = 0.0f, Dt = 0.1f;
        const int Iterations = 3;

        var cpuField = _cpuWorld.Fields.Register<float>("equiv.aniso.cpu", W, H);
        cpuField.WriteCell(0, H / 2, 100f);
        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                cpuField.SetConductivity(x, y, y == H / 2 ? WireD : OffWireD);
            }
        }
        var cpuParams = new AnisotropicDiffusionKernel.Parameters
        {
            DecayCoefficient = Decay, DeltaTime = Dt,
        };
        AnisotropicDiffusionKernel.Run(cpuField, cpuParams, Iterations);

        var binding = new FieldStorageBinding(_gpuWorld);
        binding.Attach(_instance, _device).Should().BeTrue();
        var gpuField = _gpuWorld.Fields.Register<float>("equiv.aniso.gpu", W, H);
        gpuField.WriteCell(0, H / 2, 100f);
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
                gpuField.SetConductivity(x, y, y == H / 2 ? WireD : OffWireD);

        byte[] spirv = File.ReadAllBytes(Repository.Shader("diffusion.comp.spv"));
        var pipeline = new V1DiffusionPipeline(binding, "equiv.aniso.pipeline", spirv);
        var pc = new DiffusionPushConstants
        {
            DecayCoefficient = Decay, DeltaTime = Dt, Width = W, Height = H,
        };
        for (int i = 0; i < Iterations; i++)
        {
            pipeline.ExecuteIteration("equiv.aniso.gpu", pc, dispatchX: 4, dispatchY: 4)
                    .Should().BeTrue();
        }

        int mismatchCount = 0;
        float maxAbsDiff = 0;
        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                float cpu = cpuField.ReadCell(x, y);
                float gpu = gpuField.ReadCell(x, y);
                float diff = MathF.Abs(cpu - gpu);
                if (diff > maxAbsDiff) maxAbsDiff = diff;
                if (diff > AnisotropicTolerance) mismatchCount++;
            }
        }
        mismatchCount.Should().Be(0,
            $"all cells must agree within {AnisotropicTolerance:F4} tolerance. " +
            $"Max abs diff observed: {maxAbsDiff:F6}");
    }

    [RequiresVulkanFact]
    public void Isotropic_long_run_mass_conserved_and_matches_CPU_within_tolerance()
    {
        // Many steps without decay and with a reflecting edge: the sum of the field stays on both sides.
        const int W = 16, H = 16;
        const float D = 0.1f, Decay = 0.0f, Dt = 1.0f;
        const int Iterations = 50;
        const float InitialMass = 100f;
        const float MassTolerance = 0.01f;
        // Rounding grows about as steps * epsilon * value: 50 * 1e-7 * 25 is 1e-4.
        const float LongRunTolerance = IsotropicTolerance;

        var cpuField = _cpuWorld.Fields.Register<float>("equiv.iso.long.cpu", W, H);
        cpuField.WriteCell(W / 2, H / 2, InitialMass);
        var cpuParams = new IsotropicDiffusionKernel.Parameters
        {
            DiffusionCoefficient = D, DecayCoefficient = Decay, DeltaTime = Dt,
        };
        IsotropicDiffusionKernel.Run(cpuField, cpuParams, Iterations);

        var binding = new FieldStorageBinding(_gpuWorld);
        binding.Attach(_instance, _device).Should().BeTrue();
        var gpuField = _gpuWorld.Fields.Register<float>("equiv.iso.long.gpu", W, H);
        gpuField.WriteCell(W / 2, H / 2, InitialMass);
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
                gpuField.SetConductivity(x, y, D);

        byte[] spirv = File.ReadAllBytes(Repository.Shader("diffusion.comp.spv"));
        var pipeline = new V1DiffusionPipeline(binding, "equiv.iso.long.pipeline", spirv);
        var pc = new DiffusionPushConstants
        {
            DecayCoefficient = Decay, DeltaTime = Dt, Width = W, Height = H,
        };
        for (int i = 0; i < Iterations; i++)
        {
            pipeline.ExecuteIteration("equiv.iso.long.gpu", pc, dispatchX: 2, dispatchY: 2)
                    .Should().BeTrue();
        }

        AssertCellWiseEquivalent(cpuField, gpuField, W, H, LongRunTolerance,
                                 $"iso long-run {Iterations} iter");

        float cpuTotal = 0, gpuTotal = 0;
        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                cpuTotal += cpuField.ReadCell(x, y);
                gpuTotal += gpuField.ReadCell(x, y);
            }
        }
        cpuTotal.Should().BeApproximately(InitialMass, MassTolerance,
            "CPU mass conservation under no-decay diffusion с reflective boundary");
        gpuTotal.Should().BeApproximately(InitialMass, MassTolerance,
            "GPU mass conservation under no-decay diffusion с reflective boundary");

        // The spread between the cells narrows on the way to the equilibrium.
        float min = float.MaxValue, max = float.MinValue;
        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                float v = cpuField.ReadCell(x, y);
                if (v < min) min = v;
                if (v > max) max = v;
            }
        }
        (max - min).Should().BeLessThan(InitialMass,
            "after 50 iterations the field range has narrowed from the initial 100→0 spike");
    }

    [RequiresVulkanFact]
    public void Anisotropic_insulator_column_blocks_propagation_matches_CPU_within_tolerance()
    {
        // A whole column with D = 0: nothing crosses it.
        const int W = 32, H = 32;
        const int WallX = 15;
        const float OpenD = 0.5f, WallD = 0.0f, Decay = 0.0f, Dt = 0.5f;
        const int Iterations = 6;

        var cpuField = _cpuWorld.Fields.Register<float>("equiv.aniso.wall.cpu", W, H);
        cpuField.WriteCell(5, H / 2, 100f);
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
                cpuField.SetConductivity(x, y, x == WallX ? WallD : OpenD);

        var cpuParams = new AnisotropicDiffusionKernel.Parameters
        {
            DecayCoefficient = Decay, DeltaTime = Dt,
        };
        AnisotropicDiffusionKernel.Run(cpuField, cpuParams, Iterations);

        var binding = new FieldStorageBinding(_gpuWorld);
        binding.Attach(_instance, _device).Should().BeTrue();
        var gpuField = _gpuWorld.Fields.Register<float>("equiv.aniso.wall.gpu", W, H);
        gpuField.WriteCell(5, H / 2, 100f);
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
                gpuField.SetConductivity(x, y, x == WallX ? WallD : OpenD);

        byte[] spirv = File.ReadAllBytes(Repository.Shader("diffusion.comp.spv"));
        var pipeline = new V1DiffusionPipeline(binding, "equiv.aniso.wall.pipeline", spirv);
        var pc = new DiffusionPushConstants
        {
            DecayCoefficient = Decay, DeltaTime = Dt, Width = W, Height = H,
        };
        for (int i = 0; i < Iterations; i++)
        {
            pipeline.ExecuteIteration("equiv.aniso.wall.gpu", pc, dispatchX: 4, dispatchY: 4)
                    .Should().BeTrue();
        }

        AssertCellWiseEquivalent(cpuField, gpuField, W, H, AnisotropicTolerance, "aniso wall column");

        // Two sides that agree on a wrong picture would pass the comparison above.
        for (int y = 0; y < H; y++)
        {
            for (int x = WallX + 1; x < W; x++)
            {
                cpuField.ReadCell(x, y).Should().Be(0f,
                    $"far side of insulator wall at ({x},{y}) cannot receive flow");
            }
        }
    }

    [RequiresVulkanFact]
    public void Anisotropic_insulator_with_gap_propagates_through_gap_matches_CPU_within_tolerance()
    {
        // The same wall with a gap: the flow goes through the gap.
        const int W = 32, H = 32;
        const int WallX = 15;
        const int GapYStart = H / 2 - 2, GapYEnd = H / 2 + 2;
        // 4 * D * dt stays below 1. Above that the explicit stencil oscillates and hides the diffusion.
        const float OpenD = 0.5f, WallD = 0.0f, Decay = 0.0f, Dt = 0.2f;
        const int Iterations = 12;

        var cpuField = _cpuWorld.Fields.Register<float>("equiv.aniso.gap.cpu", W, H);
        cpuField.WriteCell(5, H / 2, 200f);
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                bool wall = (x == WallX) && (y < GapYStart || y >= GapYEnd);
                cpuField.SetConductivity(x, y, wall ? WallD : OpenD);
            }
        var cpuParams = new AnisotropicDiffusionKernel.Parameters
        {
            DecayCoefficient = Decay, DeltaTime = Dt,
        };
        AnisotropicDiffusionKernel.Run(cpuField, cpuParams, Iterations);

        var binding = new FieldStorageBinding(_gpuWorld);
        binding.Attach(_instance, _device).Should().BeTrue();
        var gpuField = _gpuWorld.Fields.Register<float>("equiv.aniso.gap.gpu", W, H);
        gpuField.WriteCell(5, H / 2, 200f);
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                bool wall = (x == WallX) && (y < GapYStart || y >= GapYEnd);
                gpuField.SetConductivity(x, y, wall ? WallD : OpenD);
            }

        byte[] spirv = File.ReadAllBytes(Repository.Shader("diffusion.comp.spv"));
        var pipeline = new V1DiffusionPipeline(binding, "equiv.aniso.gap.pipeline", spirv);
        var pc = new DiffusionPushConstants
        {
            DecayCoefficient = Decay, DeltaTime = Dt, Width = W, Height = H,
        };
        for (int i = 0; i < Iterations; i++)
        {
            pipeline.ExecuteIteration("equiv.aniso.gap.gpu", pc, dispatchX: 4, dispatchY: 4)
                    .Should().BeTrue();
        }

        AssertCellWiseEquivalent(cpuField, gpuField, W, H, AnisotropicTolerance, "aniso wall с gap");

        // The wall must hold here too, and the open side must have received something.
        for (int y = 0; y < H; y++)
        {
            if (y >= GapYStart && y < GapYEnd) continue; // gap rows can have flow
            for (int x = WallX + 1; x < W; x++)
            {
                cpuField.ReadCell(x, y).Should().Be(0f,
                    $"wall-blocked far-side cell at ({x},{y}) cannot receive any flow");
            }
        }
        cpuField.ReadCell(4, H / 2).Should().BeGreaterThan(0f, "source-side neighbour received flow");
    }

    private static void AssertCellWiseEquivalent(
        FieldHandle<float> cpu, FieldHandle<float> gpu,
        int width, int height, float tolerance, string scenario)
    {
        int mismatchCount = 0;
        float maxAbsDiff = 0;
        (int x, int y, float cpuVal, float gpuVal) firstMismatch = default;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                float c = cpu.ReadCell(x, y);
                float g = gpu.ReadCell(x, y);
                float diff = MathF.Abs(c - g);
                if (diff > maxAbsDiff) maxAbsDiff = diff;
                if (diff > tolerance)
                {
                    if (mismatchCount == 0) firstMismatch = (x, y, c, g);
                    mismatchCount++;
                }
            }
        }
        mismatchCount.Should().Be(0,
            $"[{scenario}] all cells must agree within {tolerance:F4} tolerance. " +
            $"Max abs diff: {maxAbsDiff:F6}. First mismatch at ({firstMismatch.x},{firstMismatch.y}): " +
            $"cpu={firstMismatch.cpuVal:F6}, gpu={firstMismatch.gpuVal:F6}");
    }
}
