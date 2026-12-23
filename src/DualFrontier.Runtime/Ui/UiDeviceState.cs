using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Native.Vulkan;
using DualFrontier.Runtime.Sprite;

namespace DualFrontier.Runtime.Ui;

/// <summary>
/// What the views need on the graphics card: the atlas, the pipeline and the memory of the instances. A
/// constructor that throws releases what it had made.
/// </summary>
internal sealed class UiDeviceState : IDisposable
{
    private readonly VulkanDevice _device;
    private readonly int _capacity;
    private readonly float _atlasHeight;
    private readonly float _distanceRange;
    private readonly bool _targetEncodes;
    private readonly VulkanUiPipeline _pipeline = null!;
    private readonly SpriteTexture _texture = null!;
    private readonly VulkanBuffer _instances = null!;
    private readonly IntPtr _mappedInstances;
    private IntPtr _descriptorPool;
    private IntPtr _descriptorSet;
    private VulkanCommandBuffer? _lastCommandBuffer;
    private ulong _lastRecording;
    private bool _disposed;

    /// <param name="device">Draws.</param>
    /// <param name="allocator">Gives the memory.</param>
    /// <param name="uploader">Brings the atlas to the card.</param>
    /// <param name="renderPass">The pass the views are recorded in, or one compatible with it.</param>
    /// <param name="descriptorSetLayout">One sampled image for the fragment shader.</param>
    /// <param name="assets">Needed until the constructor returns.</param>
    /// <param name="targetEncodes">Whether the target turns linear light into sRGB.</param>
    /// <param name="capacity">Instances in one drawing.</param>
    public UiDeviceState(
        VulkanDevice device,
        MemoryAllocator allocator,
        TextureUploader uploader,
        VulkanRenderPass renderPass,
        SpriteDescriptorSetLayout descriptorSetLayout,
        UiAssets assets,
        bool targetEncodes,
        int capacity)
    {
        _device = device;
        _capacity = capacity;
        _targetEncodes = targetEncodes;
        _atlasHeight = assets.Atlas.Height;
        _distanceRange = assets.Atlas.DistanceRange;
        try
        {
            using (VulkanShaderModule vertex = new(device, assets.VertexShader))
            using (VulkanShaderModule fragment = new(device, assets.FragmentShader))
            {
                _pipeline = new VulkanUiPipeline(device, renderPass, vertex, fragment, descriptorSetLayout);
            }
            _texture = Upload(device, allocator, uploader, assets.Atlas);
            _instances = new VulkanBuffer(
                device, allocator, (ulong)capacity * UiInstance.Size,
                VkMemoryPropertyFlagsPublic.HostVisible | VkMemoryPropertyFlagsPublic.HostCoherent,
                VkBufferUsageFlagsPublic.VertexBuffer);
            _mappedInstances = _instances.Map();
            CreateDescriptorSet();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Replaces what <see cref="Record"/> draws.</summary>
    /// <exception cref="InvalidOperationException">
    /// A recording that draws the present instances is not submitted, and would draw the new ones.
    /// </exception>
    public unsafe void Write(ReadOnlySpan<UiInstance> instances)
    {
        if (_lastCommandBuffer is not null && _lastCommandBuffer.AwaitsSubmission(_lastRecording))
        {
            throw new InvalidOperationException(
                "A view is drawn anew while a recording of the last drawing is not submitted; both would show the " +
                "new one. Draw everything of a frame in one view.");
        }
        instances.CopyTo(new Span<UiInstance>((void*)_mappedInstances, _capacity));
    }

    public unsafe void Record(VulkanCommandBuffer commandBuffer, ReadOnlySpan<UiRun> runs, uint width, uint height)
    {
        _lastCommandBuffer = commandBuffer;
        _lastRecording = commandBuffer.Recording;
        if (runs.IsEmpty)
        {
            return;
        }

        IntPtr commands = commandBuffer.Handle;
        VkApi.vkCmdBindPipeline(commands, VkPipelineBindPoint.VK_PIPELINE_BIND_POINT_GRAPHICS, _pipeline.Handle);

        IntPtr set = _descriptorSet;
        VkApi.vkCmdBindDescriptorSets(
            commands,
            VkPipelineBindPoint.VK_PIPELINE_BIND_POINT_GRAPHICS,
            _pipeline.Layout.Handle,
            firstSet: 0,
            descriptorSetCount: 1,
            pDescriptorSets: &set,
            dynamicOffsetCount: 0,
            pDynamicOffsets: null);

        UiPushConstants constants = new()
        {
            ClipPerPixelX = 2f / width,
            ClipPerPixelY = 2f / height,
            AtlasHeight = _atlasHeight,
            DistanceRange = _distanceRange,
            TargetEncodes = _targetEncodes ? 1f : 0f,
        };
        VkApi.vkCmdPushConstants(
            commands,
            _pipeline.Layout.Handle,
            VkShaderStageFlags.VK_SHADER_STAGE_VERTEX_BIT,
            offset: 0,
            size: UiPushConstants.Size,
            pValues: &constants);

        IntPtr buffer = _instances.Handle;
        ulong offset = 0;
        VkApi.vkCmdBindVertexBuffers(commands, firstBinding: 0, bindingCount: 1, pBuffers: &buffer, pOffsets: &offset);

        UiPixelArea window = new(0, 0, (int)width, (int)height);
        UiPixelArea scissor = window;
        foreach (UiRun run in runs)
        {
            if (run.Area != scissor)
            {
                scissor = run.Area;
                SetScissor(commands, scissor);
            }
            VkApi.vkCmdDraw(
                commands, VulkanUiPipeline.VerticesPerInstance, instanceCount: (uint)run.Count, firstVertex: 0,
                firstInstance: (uint)run.First);
        }
        if (scissor != window)
        {
            SetScissor(commands, window);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        if (_descriptorPool != IntPtr.Zero)
        {
            VkApi.vkDestroyDescriptorPool(_device.Handle, _descriptorPool, IntPtr.Zero);
            _descriptorPool = IntPtr.Zero;
        }
        _instances?.Dispose();
        _texture?.Dispose();
        _pipeline?.Dispose();
        _disposed = true;
    }

    private static unsafe void SetScissor(IntPtr commands, UiPixelArea area)
    {
        VkRect2D rect = new()
        {
            offsetX = area.Left,
            offsetY = area.Top,
            width = (uint)area.Width,
            height = (uint)area.Height,
        };
        VkApi.vkCmdSetScissor(commands, 0, 1, &rect);
    }

    private static SpriteTexture Upload(
        VulkanDevice device, MemoryAllocator allocator, TextureUploader uploader, UiAtlas atlas)
    {
        VulkanImage image = new(
            device, allocator, (uint)atlas.Width, (uint)atlas.Height, VkFormatPublic.R8_UNorm,
            VkImageUsageFlagsPublic.Sampled | VkImageUsageFlagsPublic.TransferDst,
            VkMemoryPropertyFlagsPublic.DeviceLocal);
        try
        {
            uploader.Upload(image, atlas.Texels);
            VulkanSampler sampler = new(device, new SamplerOptions
            {
                MagFilter = SamplerFilterMode.Linear,
                MinFilter = SamplerFilterMode.Linear,
                WrapU = SamplerWrapMode.ClampToEdge,
                WrapV = SamplerWrapMode.ClampToEdge,
            });
            return new SpriteTexture(image, sampler);
        }
        catch
        {
            image.Dispose();
            throw;
        }
    }

    private unsafe void CreateDescriptorSet()
    {
        VkDescriptorPoolSize poolSize = new()
        {
            type = VkDescriptorType.VK_DESCRIPTOR_TYPE_COMBINED_IMAGE_SAMPLER,
            descriptorCount = 1,
        };
        VkDescriptorPoolCreateInfo poolInfo = new()
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_DESCRIPTOR_POOL_CREATE_INFO,
            maxSets = 1,
            poolSizeCount = 1,
            pPoolSizes = &poolSize,
        };
        VkResult result = VkApi.vkCreateDescriptorPool(_device.Handle, in poolInfo, IntPtr.Zero, out _descriptorPool);
        if (result != VkResult.VK_SUCCESS)
        {
            throw new InvalidOperationException($"vkCreateDescriptorPool (views) failed: {result}");
        }

        IntPtr layout = _pipeline.DescriptorSetLayout.Handle;
        VkDescriptorSetAllocateInfo allocateInfo = new()
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_DESCRIPTOR_SET_ALLOCATE_INFO,
            descriptorPool = _descriptorPool,
            descriptorSetCount = 1,
            pSetLayouts = &layout,
        };
        IntPtr set = IntPtr.Zero;
        result = VkApi.vkAllocateDescriptorSets(_device.Handle, in allocateInfo, &set);
        if (result != VkResult.VK_SUCCESS)
        {
            throw new InvalidOperationException($"vkAllocateDescriptorSets (views) failed: {result}");
        }

        VkDescriptorImageInfo imageInfo = new()
        {
            sampler = _texture.Sampler.Handle,
            imageView = _texture.Image.ViewHandle,
            imageLayout = VkImageLayout.VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL,
        };
        VkWriteDescriptorSet write = new()
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET,
            dstSet = set,
            dstBinding = 0,
            descriptorCount = 1,
            descriptorType = VkDescriptorType.VK_DESCRIPTOR_TYPE_COMBINED_IMAGE_SAMPLER,
            pImageInfo = &imageInfo,
        };
        VkApi.vkUpdateDescriptorSets(_device.Handle, 1, &write, 0, IntPtr.Zero);
        _descriptorSet = set;
    }
}
