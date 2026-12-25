using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Native.Vulkan;
using DualFrontier.Runtime.Sprite;
using DualFrontier.Runtime.Ui;

namespace DualFrontier.Runtime.Backdrop;

/// <summary>
/// A planet that turns slowly, over the whole window and behind everything else. It stands in the units of the design
/// (<see cref="UiViewport"/>), so it keeps its place beside the texts of a view at every size of the window.
///
/// <para>
/// The planet itself is costly and soft, the sky around it cheap and sharp. So the planet is drawn into a small
/// picture of one fixed size, some times in a second, and each frame draws the sky and that picture in it. What a
/// frame costs hardly grows with the window.
/// </para>
/// </summary>
public sealed unsafe class PlanetBackdrop : IDisposable
{
    // Texels on each side of the picture: half of the pixels the planet has at 1920 by 1080.
    private const uint PictureSize = 640;

    // Seconds between two drawings of the picture. The planet moves by an eighth of a pixel in that time at 1920 by 1080.
    private const double Step = 1.0 / 20.0;

    // Room for the filter beyond the rim.
    private const float Margin = 4f;

    private readonly VulkanDevice _device;
    private readonly bool _targetEncodes;

    private VulkanImage? _picture;
    private VulkanSampler? _sampler;
    private VulkanRenderPass? _picturePass;
    private VulkanFramebuffer? _pictureTarget;
    private VulkanPipelineLayout? _planetLayout;
    private VulkanGraphicsPipeline? _planetPipeline;
    private VulkanPipelineLayout? _skyLayout;
    private VulkanGraphicsPipeline? _skyPipeline;
    private IntPtr _descriptorPool;
    private IntPtr _descriptorSet;

    private (uint Seed, double Time, uint Width, uint Height)? _drawn;
    private bool _disposed;

    /// <param name="device">Draws.</param>
    /// <param name="allocator">Gives the memory of the picture, once.</param>
    /// <param name="renderPass">The pass the sky is recorded in, or one compatible with it.</param>
    /// <param name="targetFormat">What that pass draws to.</param>
    /// <param name="descriptorSetLayout">One sampled image for the fragment shader; it stays the caller's.</param>
    /// <param name="assetRoot">Holds <c>shaders/</c>.</param>
    internal PlanetBackdrop(
        VulkanDevice device,
        MemoryAllocator allocator,
        VulkanRenderPass renderPass,
        VkFormatPublic targetFormat,
        SpriteDescriptorSetLayout descriptorSetLayout,
        string assetRoot)
    {
        _device = device;
        _targetEncodes = UiRenderer.EncodesSrgb(targetFormat);
        string shaders = Path.Combine(assetRoot, "shaders");
        try
        {
            // Half floats: eight bits would show steps in the dark parts, and every device draws to this format.
            const VkFormatPublic format = VkFormatPublic.R16G16B16A16_SFloat;
            _picture = new VulkanImage(
                device, allocator, PictureSize, PictureSize, format,
                VkImageUsageFlagsPublic.ColorAttachment | VkImageUsageFlagsPublic.Sampled,
                VkMemoryPropertyFlagsPublic.DeviceLocal);
            _sampler = new VulkanSampler(device, new SamplerOptions
            {
                MagFilter = SamplerFilterMode.Linear,
                MinFilter = SamplerFilterMode.Linear,
                WrapU = SamplerWrapMode.ClampToEdge,
                WrapV = SamplerWrapMode.ClampToEdge,
            });
            _picturePass = new VulkanRenderPass(device, format, sampledAfterwards: true);
            _pictureTarget = new VulkanFramebuffer(device, _picturePass, _picture.ViewHandle, PictureSize, PictureSize);

            using VulkanShaderModule vertex = VulkanShaderModule.LoadFromFile(device, Path.Combine(shaders, "clearcolor.vert.spv"));
            using VulkanShaderModule planet = VulkanShaderModule.LoadFromFile(device, Path.Combine(shaders, "planet.frag.spv"));
            using VulkanShaderModule sky = VulkanShaderModule.LoadFromFile(device, Path.Combine(shaders, "sky.frag.spv"));
            VkPushConstantRangePublic[] constants = [new(VkShaderStageFlagsPublic.Fragment, 0, PlanetConstants.Size)];
            _planetLayout = new VulkanPipelineLayout(device, pushConstantRanges: constants);
            _planetPipeline = new VulkanGraphicsPipeline(device, _planetLayout, _picturePass, vertex, planet);
            _skyLayout = new VulkanPipelineLayout(device, [descriptorSetLayout.Handle], constants);
            _skyPipeline = new VulkanGraphicsPipeline(device, _skyLayout, renderPass, vertex, sky);
            CreateDescriptorSet(descriptorSetLayout.Handle);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Another number is another planet.</summary>
    public uint Seed { get; set; }

    /// <summary>
    /// Seconds since any moment. A double, because the turn is taken out of it before it becomes a float: a float of
    /// seconds loses the thousandths after some hours, and the planet would move in jerks.
    /// </summary>
    public double Time { get; set; }

    /// <summary>How often the picture of the planet was drawn.</summary>
    public long Drawings { get; private set; }

    /// <summary>
    /// Draws the picture of the planet anew when it is due. Outside a render pass, before <see cref="Record"/>, and
    /// with the frame before finished on the card, which may still have read the picture. The recording has to be
    /// submitted: later frames show the picture without drawing it again.
    /// </summary>
    internal void Prepare(VulkanCommandBuffer commandBuffer, uint width, uint height)
    {
        ArgumentNullException.ThrowIfNull(commandBuffer);
        ObjectDisposedException.ThrowIf(_disposed, this);

        // The step the time lies in and not the time itself, so that a picture depends on the time alone and not on
        // when the last one was drawn.
        double time = Math.Floor(Time / Step) * Step;
        if (_drawn == (Seed, time, width, height))
        {
            return;
        }

        PlanetConstants window = ConstantsAt(time, width, height);
        PlanetConstants inPicture = window;
        inPicture.CentreX = PictureSize * 0.5f;
        inPicture.CentreY = PictureSize * 0.5f;
        inPicture.Radius = window.Shrink * PictureSize;

        IntPtr commands = commandBuffer.Handle;
        VkClearValue clear = default;
        VkRenderPassBeginInfo begin = new()
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_RENDER_PASS_BEGIN_INFO,
            renderPass = _picturePass!.Handle,
            framebuffer = _pictureTarget!.Handle,
            renderArea = new VkRect2D { width = PictureSize, height = PictureSize },
            clearValueCount = 1,
            pClearValues = &clear,
        };
        VkApi.vkCmdBeginRenderPass(commands, in begin, VkSubpassContents.VK_SUBPASS_CONTENTS_INLINE);
        VkViewport viewport = new() { width = PictureSize, height = PictureSize, maxDepth = 1f };
        VkApi.vkCmdSetViewport(commands, 0, 1, &viewport);
        VkRect2D scissor = Seen(window, inPicture, width, height);
        VkApi.vkCmdSetScissor(commands, 0, 1, &scissor);
        Draw(commands, _planetPipeline!, inPicture);
        VkApi.vkCmdEndRenderPass(commands);

        _drawn = (Seed, time, width, height);
        Drawings++;
    }

    /// <summary>Records the background for a target of the given size, inside the pass, with viewport and scissor set.</summary>
    /// <exception cref="InvalidOperationException">The picture was never drawn, so it holds nothing to show.</exception>
    internal void Record(VulkanCommandBuffer commandBuffer, uint width, uint height)
    {
        ArgumentNullException.ThrowIfNull(commandBuffer);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_drawn is null)
        {
            throw new InvalidOperationException("The planet is recorded before it was prepared.");
        }

        IntPtr commands = commandBuffer.Handle;
        IntPtr set = _descriptorSet;
        VkApi.vkCmdBindDescriptorSets(
            commands, VkPipelineBindPoint.VK_PIPELINE_BIND_POINT_GRAPHICS, _skyLayout!.Handle, 0, 1, &set, 0, null);
        Draw(commands, _skyPipeline!, ConstantsAt(Time, width, height));
    }

    /// <summary>Releases everything. The device must be idle.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        if (_descriptorPool != IntPtr.Zero)
        {
            VkApi.vkDestroyDescriptorPool(_device.Handle, _descriptorPool, IntPtr.Zero);
        }
        _skyPipeline?.Dispose();
        _skyLayout?.Dispose();
        _planetPipeline?.Dispose();
        _planetLayout?.Dispose();
        _pictureTarget?.Dispose();
        _picturePass?.Dispose();
        _sampler?.Dispose();
        _picture?.Dispose();
        _disposed = true;
    }

    private PlanetConstants ConstantsAt(double time, uint width, uint height)
        => PlanetConstants.For(width, height, Seed, time, _targetEncodes) with { Shrink = 0.5f - Margin / PictureSize };

    // The part of the picture that lies in the window, with a border for the filter.
    private VkRect2D Seen(in PlanetConstants window, in PlanetConstants inPicture, uint width, uint height)
    {
        float texels = inPicture.Radius / window.Radius;
        float left = inPicture.CentreX - window.CentreX * texels, top = inPicture.CentreY - window.CentreY * texels;
        int x = Math.Clamp((int)left - 2, 0, (int)PictureSize), y = Math.Clamp((int)top - 2, 0, (int)PictureSize);
        int right = Math.Clamp((int)(left + width * texels) + 3, 0, (int)PictureSize);
        int bottom = Math.Clamp((int)(top + height * texels) + 3, 0, (int)PictureSize);
        return new VkRect2D { offsetX = x, offsetY = y, width = (uint)(right - x), height = (uint)(bottom - y) };
    }

    private static void Draw(IntPtr commands, VulkanGraphicsPipeline pipeline, PlanetConstants constants)
    {
        VkApi.vkCmdBindPipeline(commands, VkPipelineBindPoint.VK_PIPELINE_BIND_POINT_GRAPHICS, pipeline.Handle);
        VkApi.vkCmdPushConstants(
            commands, pipeline.Layout.Handle, VkShaderStageFlags.VK_SHADER_STAGE_FRAGMENT_BIT, 0, PlanetConstants.Size, &constants);
        VkApi.vkCmdDraw(commands, vertexCount: 3, instanceCount: 1, firstVertex: 0, firstInstance: 0);
    }

    private void CreateDescriptorSet(IntPtr layout)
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
            throw new InvalidOperationException($"vkCreateDescriptorPool (planet) failed: {result}");
        }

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
            throw new InvalidOperationException($"vkAllocateDescriptorSets (planet) failed: {result}");
        }

        VkDescriptorImageInfo imageInfo = new()
        {
            sampler = _sampler!.Handle,
            imageView = _picture!.ViewHandle,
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
