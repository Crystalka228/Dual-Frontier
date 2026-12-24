using System.Runtime.InteropServices;
using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Native.Vulkan;
using DualFrontier.Runtime.Sprite;

namespace DualFrontier.Runtime.Ui;

/// <summary>
/// The pipeline of the views: one <see cref="UiInstance"/> for each primitive, no vertex and no index buffer,
/// premultiplied blending. The size of the target is dynamic, so a recreated swapchain keeps it.
/// </summary>
internal sealed class VulkanUiPipeline : IDisposable
{
    /// <summary>The strip of an instance: two vertices at each corner of a ring that is closed.</summary>
    public const uint VerticesPerInstance = 10;

    private readonly IntPtr _device;
    private IntPtr _pipeline;
    private bool _disposed;

    /// <param name="device">Compiles.</param>
    /// <param name="renderPass">The pass it is used in, or one compatible with it.</param>
    /// <param name="vertexShader">Needed until the constructor returns.</param>
    /// <param name="fragmentShader">Needed until the constructor returns.</param>
    /// <param name="descriptorSetLayout">One sampled image for the fragment shader; it stays the caller's.</param>
    public VulkanUiPipeline(
        VulkanDevice device,
        VulkanRenderPass renderPass,
        VulkanShaderModule vertexShader,
        VulkanShaderModule fragmentShader,
        SpriteDescriptorSetLayout descriptorSetLayout)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(renderPass);
        ArgumentNullException.ThrowIfNull(vertexShader);
        ArgumentNullException.ThrowIfNull(fragmentShader);
        ArgumentNullException.ThrowIfNull(descriptorSetLayout);

        _device = device.Handle;
        DescriptorSetLayout = descriptorSetLayout;
        Layout = new VulkanPipelineLayout(
            device,
            descriptorSetLayouts: [descriptorSetLayout.Handle],
            pushConstantRanges: [new VkPushConstantRangePublic(VkShaderStageFlagsPublic.Vertex, Offset: 0, Size: UiPushConstants.Size)]);
        // A constructor that throws hands the caller nothing to dispose.
        try
        {
            _pipeline = Create(renderPass, vertexShader, fragmentShader);
        }
        catch
        {
            Layout.Dispose();
            throw;
        }
    }

    public IntPtr Handle => _pipeline;
    public VulkanPipelineLayout Layout { get; }
    public SpriteDescriptorSetLayout DescriptorSetLayout { get; }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        if (_pipeline != IntPtr.Zero)
        {
            VkApi.vkDestroyPipeline(_device, _pipeline, IntPtr.Zero);
            _pipeline = IntPtr.Zero;
        }
        Layout.Dispose();
        _disposed = true;
    }

    private unsafe IntPtr Create(
        VulkanRenderPass renderPass, VulkanShaderModule vertexShader, VulkanShaderModule fragmentShader)
    {
        IntPtr entryPoint = Marshal.StringToCoTaskMemUTF8("main");
        try
        {
            VkPipelineShaderStageCreateInfo* stages = stackalloc VkPipelineShaderStageCreateInfo[2];
            stages[0] = Stage(VkShaderStageFlags.VK_SHADER_STAGE_VERTEX_BIT, vertexShader, entryPoint);
            stages[1] = Stage(VkShaderStageFlags.VK_SHADER_STAGE_FRAGMENT_BIT, fragmentShader, entryPoint);

            VkVertexInputBindingDescription binding = new()
            {
                binding = 0,
                stride = UiInstance.Size,
                inputRate = VkVertexInputRate.VK_VERTEX_INPUT_RATE_INSTANCE,
            };
            VkVertexInputAttributeDescription* attributes = stackalloc VkVertexInputAttributeDescription[4];
            attributes[0] = Attribute(0, VkFormat.VK_FORMAT_R32G32B32A32_SFLOAT, nameof(UiInstance.Left));
            attributes[1] = Attribute(1, VkFormat.VK_FORMAT_R16G16B16A16_UNORM, nameof(UiInstance.AtlasLeft));
            attributes[2] = Attribute(2, VkFormat.VK_FORMAT_R8G8B8A8_UNORM, nameof(UiInstance.Colour));
            attributes[3] = Attribute(3, VkFormat.VK_FORMAT_R8G8B8A8_UINT, nameof(UiInstance.Primitive));
            VkPipelineVertexInputStateCreateInfo vertexInput = new()
            {
                sType = VkStructureType.VK_STRUCTURE_TYPE_PIPELINE_VERTEX_INPUT_STATE_CREATE_INFO,
                vertexBindingDescriptionCount = 1,
                pVertexBindingDescriptions = (IntPtr)(&binding),
                vertexAttributeDescriptionCount = 4,
                pVertexAttributeDescriptions = (IntPtr)attributes,
            };

            VkPipelineInputAssemblyStateCreateInfo inputAssembly = new()
            {
                sType = VkStructureType.VK_STRUCTURE_TYPE_PIPELINE_INPUT_ASSEMBLY_STATE_CREATE_INFO,
                topology = VkPrimitiveTopology.VK_PRIMITIVE_TOPOLOGY_TRIANGLE_STRIP,
            };
            VkPipelineViewportStateCreateInfo viewport = new()
            {
                sType = VkStructureType.VK_STRUCTURE_TYPE_PIPELINE_VIEWPORT_STATE_CREATE_INFO,
                viewportCount = 1,
                scissorCount = 1,
            };
            VkPipelineRasterizationStateCreateInfo rasterizer = new()
            {
                sType = VkStructureType.VK_STRUCTURE_TYPE_PIPELINE_RASTERIZATION_STATE_CREATE_INFO,
                polygonMode = VkPolygonMode.VK_POLYGON_MODE_FILL,
                cullMode = VkCullModeFlags.VK_CULL_MODE_NONE,
                frontFace = VkFrontFace.VK_FRONT_FACE_COUNTER_CLOCKWISE,
                lineWidth = 1f,
            };
            VkPipelineMultisampleStateCreateInfo multisample = new()
            {
                sType = VkStructureType.VK_STRUCTURE_TYPE_PIPELINE_MULTISAMPLE_STATE_CREATE_INFO,
                rasterizationSamples = VkSampleCountFlagBits.VK_SAMPLE_COUNT_1_BIT,
            };
            VkPipelineColorBlendAttachmentState attachment = new()
            {
                blendEnable = 1,
                srcColorBlendFactor = VkBlendFactor.VK_BLEND_FACTOR_ONE,
                dstColorBlendFactor = VkBlendFactor.VK_BLEND_FACTOR_ONE_MINUS_SRC_ALPHA,
                colorBlendOp = VkBlendOp.VK_BLEND_OP_ADD,
                srcAlphaBlendFactor = VkBlendFactor.VK_BLEND_FACTOR_ONE,
                dstAlphaBlendFactor = VkBlendFactor.VK_BLEND_FACTOR_ONE_MINUS_SRC_ALPHA,
                alphaBlendOp = VkBlendOp.VK_BLEND_OP_ADD,
                colorWriteMask = VkColorComponentFlags.VK_COLOR_COMPONENT_RGBA,
            };
            VkPipelineColorBlendStateCreateInfo blend = new()
            {
                sType = VkStructureType.VK_STRUCTURE_TYPE_PIPELINE_COLOR_BLEND_STATE_CREATE_INFO,
                logicOp = VkLogicOp.VK_LOGIC_OP_COPY,
                attachmentCount = 1,
                pAttachments = &attachment,
            };
            VkDynamicState* dynamicStates = stackalloc VkDynamicState[2]
            {
                VkDynamicState.VK_DYNAMIC_STATE_VIEWPORT,
                VkDynamicState.VK_DYNAMIC_STATE_SCISSOR,
            };
            VkPipelineDynamicStateCreateInfo dynamicState = new()
            {
                sType = VkStructureType.VK_STRUCTURE_TYPE_PIPELINE_DYNAMIC_STATE_CREATE_INFO,
                dynamicStateCount = 2,
                pDynamicStates = dynamicStates,
            };

            VkGraphicsPipelineCreateInfo createInfo = new()
            {
                sType = VkStructureType.VK_STRUCTURE_TYPE_GRAPHICS_PIPELINE_CREATE_INFO,
                stageCount = 2,
                pStages = stages,
                pVertexInputState = &vertexInput,
                pInputAssemblyState = &inputAssembly,
                pViewportState = &viewport,
                pRasterizationState = &rasterizer,
                pMultisampleState = &multisample,
                pColorBlendState = &blend,
                pDynamicState = &dynamicState,
                layout = Layout.Handle,
                renderPass = renderPass.Handle,
                basePipelineIndex = -1,
            };
            IntPtr pipeline = IntPtr.Zero;
            VkResult result = VkApi.vkCreateGraphicsPipelines(
                _device,
                pipelineCache: IntPtr.Zero,
                createInfoCount: 1,
                pCreateInfos: &createInfo,
                pAllocator: IntPtr.Zero,
                pPipelines: &pipeline);
            if (result != VkResult.VK_SUCCESS)
            {
                throw new InvalidOperationException($"vkCreateGraphicsPipelines failed (views): {result}");
            }
            return pipeline;
        }
        finally
        {
            Marshal.FreeCoTaskMem(entryPoint);
        }
    }

    private static unsafe VkPipelineShaderStageCreateInfo Stage(
        VkShaderStageFlags stage, VulkanShaderModule module, IntPtr entryPoint)
        => new()
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_PIPELINE_SHADER_STAGE_CREATE_INFO,
            stage = stage,
            module = module.Handle,
            pName = (byte*)entryPoint,
        };

    private static VkVertexInputAttributeDescription Attribute(uint location, VkFormat format, string firstField)
        => new()
        {
            location = location,
            binding = 0,
            format = format,
            offset = (uint)Marshal.OffsetOf<UiInstance>(firstField),
        };
}

/// <summary>What the vertex shader gets for a whole drawing.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct UiPushConstants
{
    public const int Size = 20;

    public float ClipPerPixelX, ClipPerPixelY, AtlasHeight, DistanceRange;

    /// <summary>1 when the target turns linear light into sRGB, 0 when it stores what it is given.</summary>
    public float TargetEncodes;
}
