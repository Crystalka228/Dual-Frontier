using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace DualFrontier.Runtime.Compute;

/// <summary>
/// Managed wrapper of the diffusion compute pipeline (VULKAN_SUBSTRATE section 4.3,
/// V1 diffusion). Registers the pipeline on the native side and runs one
/// iteration per call, with a <see cref="DiffusionPushConstants"/> payload.
/// </summary>
/// <remarks>
/// The pipeline carries the shader and no gameplay parameter (К-L9, vanilla = mods). The
/// caller supplies the decay and the time step with every dispatch; the diffusion
/// coefficient is the conductivity map of the field.
/// </remarks>
public sealed class V1DiffusionPipeline
{
    private readonly FieldStorageBinding _binding;
    private readonly uint _pipelineId;

    /// <summary>Native pipeline id returned by <see cref="FieldStorageBinding.Register"/>.</summary>
    public uint PipelineId => _pipelineId;

    /// <summary>
    /// Registers the diffusion pipeline on the native side. The SPIR-V must match
    /// <c>tools/shaders/diffusion.comp</c> (3 storage
    /// buffer bindings: input / output / conductivity; 16-byte push constant block
    /// matching <see cref="DiffusionPushConstants"/>).
    /// </summary>
    /// <exception cref="InvalidOperationException">Pipeline registration failed.</exception>
    public V1DiffusionPipeline(FieldStorageBinding binding, string pipelineName, ReadOnlySpan<byte> diffusionSpirv)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentException.ThrowIfNullOrEmpty(pipelineName);

        _binding = binding;
        _pipelineId = binding.Register(
            pipelineName, diffusionSpirv,
            descriptorBindingCount: 3,
            pushConstantSize: (uint)Marshal.SizeOf<DiffusionPushConstants>());

        if (_pipelineId == 0)
        {
            throw new InvalidOperationException(
                $"V1 diffusion pipeline registration failed for '{pipelineName}'. " +
                "Causes: duplicate name, Vulkan not attached, invalid SPIR-V, or " +
                "compute pipeline / descriptor set layout / pipeline layout creation error.");
        }
    }

    /// <summary>
    /// Executes one diffusion iteration on the named field and blocks until the compute
    /// fence signals (К-L7). The caller owns the iteration loop.
    /// <para>
    /// The result is copied back into the field's primary storage, so the next iteration
    /// reads it as it is. Do not call
    /// <see cref="DualFrontier.Core.Interop.FieldHandle{T}.SwapBuffers"/> between
    /// iterations: no dispatch writes the back buffer, and a swap would replace the result
    /// with its contents.
    /// </para>
    /// </summary>
    /// <returns><c>true</c> on success; <c>false</c> if the dispatch failed (the field is not
    /// registered, or a Vulkan error).</returns>
    public bool ExecuteIteration(string fieldName, DiffusionPushConstants pushConstants,
                                 uint dispatchX, uint dispatchY)
    {
        ArgumentException.ThrowIfNullOrEmpty(fieldName);

        ReadOnlySpan<byte> pcBytes = MemoryMarshal.AsBytes(
            new ReadOnlySpan<DiffusionPushConstants>(in pushConstants));

        return _binding.DispatchField(fieldName, _pipelineId, pcBytes,
                                      dispatchX, dispatchY, z: 1);
    }
}
