using System.Numerics;
using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Native.Vulkan;

namespace DualFrontier.Runtime.Sprite;

/// <summary>
/// Draws one batch of sprites per frame: <see cref="BeginFrame"/>, <see cref="Submit"/> for each
/// sprite, <see cref="EndFrame(VulkanCommandBuffer, Camera2D)"/>. Sprites are grouped by texture, so
/// sprites of different textures are not drawn in the order they were submitted. All sprites of a
/// frame belong in one batch; <see cref="VertexBufferRing"/> says when the next batch may begin.
/// </summary>
public sealed class SpriteRenderer : IDisposable
{
    // One descriptor set per texture, kept until the renderer is disposed; the next texture throws.
    private const uint DescriptorPoolCapacity = 64;
    private const int DefaultMaxSpritesPerFrame = 10_000;

    private readonly VulkanDevice _device;
    private readonly VulkanSpritePipeline _pipeline;
    private readonly VertexBufferRing _vertexRing;
    private readonly SpriteIndexBuffer _indexBuffer;
    private readonly int _maxSpritesPerFrame;
    private readonly Dictionary<SpriteTexture, List<Sprite>> _frameAtlasGroups = new();
    private readonly Dictionary<SpriteTexture, IntPtr> _descriptorSetCache = new();
    private IntPtr _descriptorPool;
    private uint _currentFrameIndex;
    private bool _frameActive;
    private bool _disposed;

    public int MaxSpritesPerFrame => _maxSpritesPerFrame;
    public int CurrentFrameSubmissionCount
    {
        get
        {
            int total = 0;
            foreach (var list in _frameAtlasGroups.Values)
            {
                total += list.Count;
            }
            return total;
        }
    }
    public int CachedDescriptorSetCount => _descriptorSetCache.Count;

    public SpriteRenderer(
        VulkanDevice device,
        MemoryAllocator allocator,
        VulkanSpritePipeline pipeline,
        int swapchainImageCount,
        int maxSpritesPerFrame = DefaultMaxSpritesPerFrame)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(allocator);
        ArgumentNullException.ThrowIfNull(pipeline);
        if (swapchainImageCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(swapchainImageCount));
        }
        if (maxSpritesPerFrame <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxSpritesPerFrame), "Must be positive.");
        }

        _device = device;
        _pipeline = pipeline;
        _maxSpritesPerFrame = maxSpritesPerFrame;

        _vertexRing = new VertexBufferRing(device, allocator, swapchainImageCount, maxSpritesPerFrame);
        // A failed construction hands the caller nothing to dispose.
        try
        {
            _indexBuffer = new SpriteIndexBuffer(
                device, allocator, Math.Min(maxSpritesPerFrame, SpriteIndexBuffer.MaxUint16Quads));
            CreateDescriptorPool();
        }
        catch
        {
            _indexBuffer?.Dispose();
            _vertexRing.Dispose();
            throw;
        }
    }

    private unsafe void CreateDescriptorPool()
    {
        var poolSize = new VkDescriptorPoolSize
        {
            type = VkDescriptorType.VK_DESCRIPTOR_TYPE_COMBINED_IMAGE_SAMPLER,
            descriptorCount = DescriptorPoolCapacity,
        };
        var poolInfo = new VkDescriptorPoolCreateInfo
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_DESCRIPTOR_POOL_CREATE_INFO,
            pNext = IntPtr.Zero,
            flags = 0,
            maxSets = DescriptorPoolCapacity,
            poolSizeCount = 1,
            _padBeforePool = 0,
            pPoolSizes = &poolSize,
        };
        VkResult result = VkApi.vkCreateDescriptorPool(_device.Handle, in poolInfo, IntPtr.Zero, out _descriptorPool);
        if (result != VkResult.VK_SUCCESS)
        {
            throw new InvalidOperationException($"vkCreateDescriptorPool failed: {result}");
        }
    }

    /// <summary>
    /// Starts a batch in the vertex slot of <paramref name="frameIndex"/>, usually the swapchain image
    /// index. Throws while a batch recorded for that slot is not submitted.
    /// </summary>
    public void BeginFrame(uint frameIndex)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_frameActive)
        {
            throw new InvalidOperationException("SpriteRenderer.BeginFrame called twice without EndFrame.");
        }

        _currentFrameIndex = frameIndex;
        _frameAtlasGroups.Clear();
        _vertexRing.BeginFrame(frameIndex);
        _frameActive = true;
    }

    /// <summary>Adds a sprite to the batch; throws when <see cref="MaxSpritesPerFrame"/> is reached.</summary>
    public void Submit(Sprite sprite)
    {
        if (!_frameActive)
        {
            throw new InvalidOperationException("SpriteRenderer.Submit called without BeginFrame.");
        }
        if (sprite.Texture is null)
        {
            throw new ArgumentNullException(nameof(sprite), "Sprite.Texture is null.");
        }

        if (CurrentFrameSubmissionCount >= _maxSpritesPerFrame)
        {
            throw new InvalidOperationException(
                $"SpriteRenderer frame capacity exceeded ({_maxSpritesPerFrame} sprites). " +
                "Construct the renderer with a larger maxSpritesPerFrame.");
        }

        if (!_frameAtlasGroups.TryGetValue(sprite.Texture, out var list))
        {
            list = new List<Sprite>();
            _frameAtlasGroups[sprite.Texture] = list;
        }
        list.Add(sprite);
    }

    /// <summary>Records the batch as seen by <paramref name="camera"/>.</summary>
    public unsafe void EndFrame(VulkanCommandBuffer commandBuffer, Camera2D camera)
    {
        ArgumentNullException.ThrowIfNull(camera);
        EndFrame(commandBuffer, camera.ViewProjectionMatrix);
    }

    /// <summary>
    /// Records the batch with an explicit model-view-projection matrix, inside the render pass the
    /// caller began on <paramref name="commandBuffer"/>.
    /// </summary>
    public unsafe void EndFrame(VulkanCommandBuffer commandBuffer, Matrix4x4 mvp)
    {
        if (!_frameActive)
        {
            throw new InvalidOperationException("SpriteRenderer.EndFrame called without BeginFrame.");
        }
        ArgumentNullException.ThrowIfNull(commandBuffer);

        try
        {
            var atlasDrawRanges = new List<(SpriteTexture Texture, int FirstQuad, int QuadCount)>();
            int totalSpritesWritten = 0;

            foreach (var kvp in _frameAtlasGroups)
            {
                SpriteTexture texture = kvp.Key;
                List<Sprite> sprites = kvp.Value;
                atlasDrawRanges.Add((texture, totalSpritesWritten, sprites.Count));

                foreach (Sprite sprite in sprites)
                {
                    WriteSpriteVertices(sprite);
                    totalSpritesWritten++;
                }
            }

            ulong vertexChunkOffset = _vertexRing.EndFrame(commandBuffer);

            VkApi.vkCmdBindPipeline(
                commandBuffer.Handle,
                VkPipelineBindPoint.VK_PIPELINE_BIND_POINT_GRAPHICS,
                _pipeline.Handle);

            VkApi.vkCmdPushConstants(
                commandBuffer.Handle,
                _pipeline.Layout.Handle,
                VkShaderStageFlags.VK_SHADER_STAGE_VERTEX_BIT,
                offset: 0,
                size: 64,
                pValues: &mvp);

            IntPtr vbuffer = _vertexRing.Handle;
            ulong vbufferOffset = vertexChunkOffset;
            VkApi.vkCmdBindVertexBuffers(
                commandBuffer.Handle,
                firstBinding: 0,
                bindingCount: 1,
                pBuffers: &vbuffer,
                pOffsets: &vbufferOffset);

            VkApi.vkCmdBindIndexBuffer(
                commandBuffer.Handle,
                _indexBuffer.Handle,
                offset: 0,
                VkIndexType.VK_INDEX_TYPE_UINT16);

            foreach (var range in atlasDrawRanges)
            {
                IntPtr descriptorSet = GetOrCreateDescriptorSet(range.Texture);
                IntPtr setHandle = descriptorSet;
                VkApi.vkCmdBindDescriptorSets(
                    commandBuffer.Handle,
                    VkPipelineBindPoint.VK_PIPELINE_BIND_POINT_GRAPHICS,
                    _pipeline.Layout.Handle,
                    firstSet: 0,
                    descriptorSetCount: 1,
                    pDescriptorSets: &setHandle,
                    dynamicOffsetCount: 0,
                    pDynamicOffsets: null);

                // The index buffer covers QuadCapacity quads from vertex 0, so every draw starts at
                // index 0 and the vertex offset alone selects the quads.
                for (int drawn = 0; drawn < range.QuadCount; drawn += _indexBuffer.QuadCapacity)
                {
                    int quads = Math.Min(range.QuadCount - drawn, _indexBuffer.QuadCapacity);
                    VkApi.vkCmdDrawIndexed(
                        commandBuffer.Handle,
                        indexCount: (uint)(quads * SpriteIndexBuffer.IndicesPerQuad),
                        instanceCount: 1,
                        firstIndex: 0,
                        vertexOffset: (range.FirstQuad + drawn) * 4,
                        firstInstance: 0);
                }
            }
        }
        finally
        {
            _frameActive = false;
        }
    }

    private void WriteSpriteVertices(Sprite sprite)
    {
        Vector2 halfSize = new(sprite.Transform.Scale.X * 0.5f, sprite.Transform.Scale.Y * 0.5f);
        Vector2 pos = sprite.Transform.Position;
        AtlasRegion uv = sprite.Region;
        uint tint = sprite.Transform.TintRgba;

        // Vulkan clip space has +Y down, so the top edge is the smaller Y.
        SpriteVertex tl = new(new Vector2(pos.X - halfSize.X, pos.Y - halfSize.Y), new Vector2(uv.U0, uv.V0), tint);
        SpriteVertex tr = new(new Vector2(pos.X + halfSize.X, pos.Y - halfSize.Y), new Vector2(uv.U1, uv.V0), tint);
        SpriteVertex br = new(new Vector2(pos.X + halfSize.X, pos.Y + halfSize.Y), new Vector2(uv.U1, uv.V1), tint);
        SpriteVertex bl = new(new Vector2(pos.X - halfSize.X, pos.Y + halfSize.Y), new Vector2(uv.U0, uv.V1), tint);

        _vertexRing.WriteSprite(in tl, in tr, in br, in bl);
    }

    private unsafe IntPtr GetOrCreateDescriptorSet(SpriteTexture texture)
    {
        if (_descriptorSetCache.TryGetValue(texture, out IntPtr cached))
        {
            return cached;
        }
        if (_descriptorSetCache.Count >= DescriptorPoolCapacity)
        {
            throw new InvalidOperationException(
                $"SpriteRenderer descriptor pool exhausted ({DescriptorPoolCapacity} textures).");
        }

        IntPtr layout = _pipeline.DescriptorSetLayout.Handle;
        var allocInfo = new VkDescriptorSetAllocateInfo
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_DESCRIPTOR_SET_ALLOCATE_INFO,
            pNext = IntPtr.Zero,
            descriptorPool = _descriptorPool,
            descriptorSetCount = 1,
            _padBeforeLayouts = 0,
            pSetLayouts = &layout,
        };
        IntPtr descriptorSet = IntPtr.Zero;
        VkResult allocResult = VkApi.vkAllocateDescriptorSets(_device.Handle, in allocInfo, &descriptorSet);
        if (allocResult != VkResult.VK_SUCCESS)
        {
            throw new InvalidOperationException($"vkAllocateDescriptorSets failed: {allocResult}");
        }

        var imageInfo = new VkDescriptorImageInfo
        {
            sampler = texture.Sampler.Handle,
            imageView = texture.Image.ViewHandle,
            imageLayout = VkImageLayout.VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL,
            _padTrailing = 0,
        };
        var write = new VkWriteDescriptorSet
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET,
            pNext = IntPtr.Zero,
            dstSet = descriptorSet,
            dstBinding = 0,
            dstArrayElement = 0,
            descriptorCount = 1,
            descriptorType = VkDescriptorType.VK_DESCRIPTOR_TYPE_COMBINED_IMAGE_SAMPLER,
            pImageInfo = &imageInfo,
            pBufferInfo = null,
            pTexelBufferView = IntPtr.Zero,
        };
        VkApi.vkUpdateDescriptorSets(_device.Handle, 1, &write, 0, IntPtr.Zero);

        _descriptorSetCache[texture] = descriptorSet;
        return descriptorSet;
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
        _indexBuffer.Dispose();
        _vertexRing.Dispose();
        _descriptorSetCache.Clear();
        _disposed = true;
    }
}
