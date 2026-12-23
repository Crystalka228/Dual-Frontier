using System.Runtime.InteropServices;

namespace DualFrontier.Runtime.Native.Vulkan;

// Every struct has the layout and the size of its C original on a 64-bit host: the driver reads and
// writes the whole of it, so a shorter one corrupts memory. The _pad fields stand where the C compiler
// pads. A new struct gets a size test in VulkanStructSizeTests.

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkApplicationInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal byte* pApplicationName;
    internal uint applicationVersion;
    internal byte* pEngineName;
    internal uint engineVersion;
    internal uint apiVersion;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkInstanceCreateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint flags;
    internal VkApplicationInfo* pApplicationInfo;
    internal uint enabledLayerCount;
    internal byte** ppEnabledLayerNames;
    internal uint enabledExtensionCount;
    internal byte** ppEnabledExtensionNames;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkPhysicalDeviceProperties
{
    internal uint apiVersion;
    internal uint driverVersion;
    internal uint vendorID;
    internal uint deviceID;
    internal VkPhysicalDeviceType deviceType;
    internal fixed byte deviceName[VkConstants.VK_MAX_PHYSICAL_DEVICE_NAME_SIZE];
    internal fixed byte pipelineCacheUUID[VkConstants.VK_UUID_SIZE];
    internal fixed byte _padBeforeLimits[4];
    // The limits hold 64-bit fields, so C aligns them to 8 bytes. Nothing reads them.
    internal fixed byte limits[VkConstants.VK_PHYSICAL_DEVICE_LIMITS_SIZE];
    internal fixed byte sparseProperties[VkConstants.VK_PHYSICAL_DEVICE_SPARSE_PROPERTIES_SIZE];
    internal fixed byte _padTrailing[4];
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkQueueFamilyProperties
{
    internal VkQueueFlags queueFlags;
    internal uint queueCount;
    internal uint timestampValidBits;
    internal uint minImageTransferGranularityWidth;
    internal uint minImageTransferGranularityHeight;
    internal uint minImageTransferGranularityDepth;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkDeviceQueueCreateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint flags;
    internal uint queueFamilyIndex;
    internal uint queueCount;
    internal float* pQueuePriorities;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkDeviceCreateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint flags;
    internal uint queueCreateInfoCount;
    internal VkDeviceQueueCreateInfo* pQueueCreateInfos;
    // Vulkan ignores device layers; the two fields hold their place in the struct.
    internal uint enabledLayerCount;
    internal byte** ppEnabledLayerNames;
    internal uint enabledExtensionCount;
    internal byte** ppEnabledExtensionNames;
    internal IntPtr pEnabledFeatures;    // VkPhysicalDeviceFeatures*
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkDebugUtilsMessengerCreateInfoEXT
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint flags;
    internal VkDebugUtilsMessageSeverityFlagsEXT messageSeverity;
    internal VkDebugUtilsMessageTypeFlagsEXT messageType;
    internal IntPtr pfnUserCallback;
    internal IntPtr pUserData;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkDebugUtilsMessengerCallbackDataEXT
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint flags;
    internal byte* pMessageIdName;
    internal int messageIdNumber;
    internal byte* pMessage;
    internal uint queueLabelCount;
    internal IntPtr pQueueLabels;
    internal uint cmdBufLabelCount;
    internal IntPtr pCmdBufLabels;
    internal uint objectCount;
    internal IntPtr pObjects;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkWin32SurfaceCreateInfoKHR
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint flags;
    internal IntPtr hinstance;
    internal IntPtr hwnd;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkXcbSurfaceCreateInfoKHR
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint flags;
    internal IntPtr connection;
    internal uint window;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkExtent2D
{
    internal uint width;
    internal uint height;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkExtent3D
{
    internal uint width;
    internal uint height;
    internal uint depth;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkRect2D
{
    internal int offsetX;
    internal int offsetY;
    internal uint width;
    internal uint height;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkComponentMapping
{
    internal VkComponentSwizzle r;
    internal VkComponentSwizzle g;
    internal VkComponentSwizzle b;
    internal VkComponentSwizzle a;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkImageSubresourceRange
{
    internal VkImageAspectFlags aspectMask;
    internal uint baseMipLevel;
    internal uint levelCount;
    internal uint baseArrayLayer;
    internal uint layerCount;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkMemoryType
{
    internal VkMemoryPropertyFlags propertyFlags;
    internal uint heapIndex;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkMemoryHeap
{
    internal ulong size;
    internal VkMemoryHeapFlags flags;
    internal uint _padTrailing;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkMemoryRequirements
{
    internal ulong size;
    internal ulong alignment;
    internal uint memoryTypeBits;
    internal uint _padTrailing;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkPhysicalDeviceMemoryProperties
{
    internal uint memoryTypeCount;
    internal fixed byte _memoryTypesData[VkConstants.VK_MAX_MEMORY_TYPES * 8];
    internal uint memoryHeapCount;
    internal fixed byte _memoryHeapsData[VkConstants.VK_MAX_MEMORY_HEAPS * 16];

    internal VkMemoryType GetMemoryType(int index)
    {
        fixed (byte* p = _memoryTypesData)
        {
            return ((VkMemoryType*)p)[index];
        }
    }

    internal VkMemoryHeap GetMemoryHeap(int index)
    {
        fixed (byte* p = _memoryHeapsData)
        {
            return ((VkMemoryHeap*)p)[index];
        }
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkMemoryAllocateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal ulong allocationSize;
    internal uint memoryTypeIndex;
    internal uint _padTrailing;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkBufferCreateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint flags;
    internal uint _padBeforeSize;
    internal ulong size;
    internal VkBufferUsageFlags usage;
    internal VkSharingMode sharingMode;
    internal uint queueFamilyIndexCount;
    internal uint _padBeforePtr;
    internal uint* pQueueFamilyIndices;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkImageCreateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint flags;
    internal VkImageType imageType;
    internal VkFormat format;
    internal VkExtent3D extent;
    internal uint mipLevels;
    internal uint arrayLayers;
    internal VkSampleCountFlagBits samples;
    internal VkImageTiling tiling;
    internal VkImageUsageFlags usage;
    internal VkSharingMode sharingMode;
    internal uint queueFamilyIndexCount;
    internal uint _padBeforePtr;
    internal uint* pQueueFamilyIndices;
    internal VkImageLayout initialLayout;
    internal uint _padTrailing;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkImageViewCreateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint flags;
    internal uint _padBeforeImage;
    internal IntPtr image;
    internal VkImageViewType viewType;
    internal VkFormat format;
    internal VkComponentMapping components;
    internal VkImageSubresourceRange subresourceRange;
    internal uint _padTrailing;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkSurfaceCapabilitiesKHR
{
    internal uint minImageCount;
    internal uint maxImageCount;
    internal VkExtent2D currentExtent;
    internal VkExtent2D minImageExtent;
    internal VkExtent2D maxImageExtent;
    internal uint maxImageArrayLayers;
    internal VkSurfaceTransformFlagsKHR supportedTransforms;
    internal VkSurfaceTransformFlagsKHR currentTransform;
    internal VkCompositeAlphaFlagsKHR supportedCompositeAlpha;
    internal VkImageUsageFlags supportedUsageFlags;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkSurfaceFormatKHR
{
    internal VkFormat format;
    internal VkColorSpaceKHR colorSpace;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkSwapchainCreateInfoKHR
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint flags;
    internal uint _padBeforeSurface;
    internal IntPtr surface;
    internal uint minImageCount;
    internal VkFormat imageFormat;
    internal VkColorSpaceKHR imageColorSpace;
    internal VkExtent2D imageExtent;
    internal uint imageArrayLayers;
    internal VkImageUsageFlags imageUsage;
    internal VkSharingMode imageSharingMode;
    internal uint queueFamilyIndexCount;
    internal uint _padBeforePtr;
    internal uint* pQueueFamilyIndices;
    internal VkSurfaceTransformFlagsKHR preTransform;
    internal VkCompositeAlphaFlagsKHR compositeAlpha;
    internal VkPresentModeKHR presentMode;
    internal uint clipped;       // VkBool32
    internal IntPtr oldSwapchain;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkPresentInfoKHR
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint waitSemaphoreCount;
    internal uint _padBeforeWaitSem;
    internal IntPtr* pWaitSemaphores;
    internal uint swapchainCount;
    internal uint _padBeforeSwapchains;
    internal IntPtr* pSwapchains;
    internal uint* pImageIndices;
    internal VkResult* pResults;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkAttachmentDescription
{
    internal uint flags;
    internal VkFormat format;
    internal VkSampleCountFlagBits samples;
    internal VkAttachmentLoadOp loadOp;
    internal VkAttachmentStoreOp storeOp;
    internal VkAttachmentLoadOp stencilLoadOp;
    internal VkAttachmentStoreOp stencilStoreOp;
    internal VkImageLayout initialLayout;
    internal VkImageLayout finalLayout;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkAttachmentReference
{
    internal uint attachment;
    internal VkImageLayout layout;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkSubpassDescription
{
    internal uint flags;
    internal VkPipelineBindPoint pipelineBindPoint;
    internal uint inputAttachmentCount;
    internal uint _padBeforeInput;
    internal VkAttachmentReference* pInputAttachments;
    internal uint colorAttachmentCount;
    internal uint _padBeforeColor;
    internal VkAttachmentReference* pColorAttachments;
    internal VkAttachmentReference* pResolveAttachments;
    internal VkAttachmentReference* pDepthStencilAttachment;
    internal uint preserveAttachmentCount;
    internal uint _padBeforePreserve;
    internal uint* pPreserveAttachments;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkSubpassDependency
{
    internal uint srcSubpass;
    internal uint dstSubpass;
    internal VkPipelineStageFlags srcStageMask;
    internal VkPipelineStageFlags dstStageMask;
    internal VkAccessFlags srcAccessMask;
    internal VkAccessFlags dstAccessMask;
    internal VkDependencyFlags dependencyFlags;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkRenderPassCreateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint flags;
    internal uint attachmentCount;
    internal VkAttachmentDescription* pAttachments;
    internal uint subpassCount;
    internal uint _padBeforeSubpasses;
    internal VkSubpassDescription* pSubpasses;
    internal uint dependencyCount;
    internal uint _padBeforeDeps;
    internal VkSubpassDependency* pDependencies;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkFramebufferCreateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint flags;
    internal uint _padBeforeRenderPass;
    internal IntPtr renderPass;
    internal uint attachmentCount;
    internal uint _padBeforeAttachments;
    internal IntPtr* pAttachments;     // VkImageView*
    internal uint width;
    internal uint height;
    internal uint layers;
    internal uint _padTrailing;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkCommandPoolCreateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal VkCommandPoolCreateFlags flags;
    internal uint queueFamilyIndex;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkCommandBufferAllocateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal IntPtr commandPool;
    internal VkCommandBufferLevel level;
    internal uint commandBufferCount;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkCommandBufferBeginInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal VkCommandBufferUsageFlags flags;
    internal uint _padBeforePtr;
    internal IntPtr pInheritanceInfo;
}

[StructLayout(LayoutKind.Explicit, Size = 16)]
internal unsafe struct VkClearColorValue
{
    [FieldOffset(0)] internal fixed float float32[4];
    [FieldOffset(0)] internal fixed int int32[4];
    [FieldOffset(0)] internal fixed uint uint32[4];
}

[StructLayout(LayoutKind.Explicit, Size = 16)]
internal struct VkClearValue
{
    [FieldOffset(0)] internal VkClearColorValue color;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkRenderPassBeginInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal IntPtr renderPass;
    internal IntPtr framebuffer;
    internal VkRect2D renderArea;
    internal uint clearValueCount;
    internal uint _padBeforePtr;
    internal VkClearValue* pClearValues;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkSubmitInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint waitSemaphoreCount;
    internal uint _padBeforeWaitSem;
    internal IntPtr* pWaitSemaphores;
    internal VkPipelineStageFlags* pWaitDstStageMask;
    internal uint commandBufferCount;
    internal uint _padBeforeCmd;
    internal IntPtr* pCommandBuffers;
    internal uint signalSemaphoreCount;
    internal uint _padBeforeSignal;
    internal IntPtr* pSignalSemaphores;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkFenceCreateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal VkFenceCreateFlags flags;
    internal uint _padTrailing;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkSemaphoreCreateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint flags;
    internal uint _padTrailing;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkViewport
{
    internal float x;
    internal float y;
    internal float width;
    internal float height;
    internal float minDepth;
    internal float maxDepth;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkShaderModuleCreateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint flags;
    internal uint _padBeforeCodeSize;
    internal nuint codeSize;    // size_t
    internal uint* pCode;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkPipelineShaderStageCreateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint flags;
    internal VkShaderStageFlags stage;
    internal IntPtr module;
    internal byte* pName;
    internal IntPtr pSpecializationInfo;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkPipelineVertexInputStateCreateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint flags;
    internal uint vertexBindingDescriptionCount;
    internal IntPtr pVertexBindingDescriptions;
    internal uint vertexAttributeDescriptionCount;
    internal uint _padBeforeAttrPtr;
    internal IntPtr pVertexAttributeDescriptions;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkPipelineInputAssemblyStateCreateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint flags;
    internal VkPrimitiveTopology topology;
    internal uint primitiveRestartEnable;     // VkBool32
    internal uint _padTrailing;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkPipelineViewportStateCreateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint flags;
    internal uint viewportCount;
    internal VkViewport* pViewports;
    internal uint scissorCount;
    internal uint _padBeforeScissorPtr;
    internal VkRect2D* pScissors;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkPipelineRasterizationStateCreateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint flags;
    internal uint depthClampEnable;            // VkBool32
    internal uint rasterizerDiscardEnable;     // VkBool32
    internal VkPolygonMode polygonMode;
    internal VkCullModeFlags cullMode;
    internal VkFrontFace frontFace;
    internal uint depthBiasEnable;             // VkBool32
    internal float depthBiasConstantFactor;
    internal float depthBiasClamp;
    internal float depthBiasSlopeFactor;
    internal float lineWidth;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkPipelineMultisampleStateCreateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint flags;
    internal VkSampleCountFlagBits rasterizationSamples;
    internal uint sampleShadingEnable;     // VkBool32
    internal float minSampleShading;
    internal uint* pSampleMask;
    internal uint alphaToCoverageEnable;   // VkBool32
    internal uint alphaToOneEnable;        // VkBool32
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkPipelineColorBlendAttachmentState
{
    internal uint blendEnable;                     // VkBool32
    internal VkBlendFactor srcColorBlendFactor;
    internal VkBlendFactor dstColorBlendFactor;
    internal VkBlendOp colorBlendOp;
    internal VkBlendFactor srcAlphaBlendFactor;
    internal VkBlendFactor dstAlphaBlendFactor;
    internal VkBlendOp alphaBlendOp;
    internal VkColorComponentFlags colorWriteMask;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkPipelineColorBlendStateCreateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint flags;
    internal uint logicOpEnable;           // VkBool32
    internal VkLogicOp logicOp;
    internal uint attachmentCount;
    internal VkPipelineColorBlendAttachmentState* pAttachments;
    internal fixed float blendConstants[4];
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkPipelineDynamicStateCreateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint flags;
    internal uint dynamicStateCount;
    internal VkDynamicState* pDynamicStates;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkPipelineLayoutCreateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint flags;
    internal uint setLayoutCount;
    internal IntPtr* pSetLayouts;            // VkDescriptorSetLayout*
    internal uint pushConstantRangeCount;
    internal uint _padBeforePushPtr;
    internal IntPtr pPushConstantRanges;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkGraphicsPipelineCreateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint flags;
    internal uint stageCount;
    internal VkPipelineShaderStageCreateInfo* pStages;
    internal VkPipelineVertexInputStateCreateInfo* pVertexInputState;
    internal VkPipelineInputAssemblyStateCreateInfo* pInputAssemblyState;
    internal IntPtr pTessellationState;
    internal VkPipelineViewportStateCreateInfo* pViewportState;
    internal VkPipelineRasterizationStateCreateInfo* pRasterizationState;
    internal VkPipelineMultisampleStateCreateInfo* pMultisampleState;
    internal IntPtr pDepthStencilState;
    internal VkPipelineColorBlendStateCreateInfo* pColorBlendState;
    internal VkPipelineDynamicStateCreateInfo* pDynamicState;
    internal IntPtr layout;
    internal IntPtr renderPass;
    internal uint subpass;
    internal uint _padBeforeBase;
    internal IntPtr basePipelineHandle;
    internal int basePipelineIndex;
    internal uint _padTrailing;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkComputePipelineCreateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint flags;
    internal uint _padBeforeStage;
    internal VkPipelineShaderStageCreateInfo stage;
    internal IntPtr layout;
    internal IntPtr basePipelineHandle;
    internal int basePipelineIndex;
    internal uint _padTrailing;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkDescriptorSetLayoutBinding
{
    internal uint binding;
    internal VkDescriptorType descriptorType;
    internal uint descriptorCount;
    internal VkShaderStageFlags stageFlags;
    internal IntPtr pImmutableSamplers;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkDescriptorSetLayoutCreateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint flags;
    internal uint bindingCount;
    internal VkDescriptorSetLayoutBinding* pBindings;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkDescriptorPoolSize
{
    internal VkDescriptorType type;
    internal uint descriptorCount;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkDescriptorPoolCreateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal VkDescriptorPoolCreateFlags flags;
    internal uint maxSets;
    internal uint poolSizeCount;
    internal uint _padBeforePool;
    internal VkDescriptorPoolSize* pPoolSizes;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkDescriptorSetAllocateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal IntPtr descriptorPool;
    internal uint descriptorSetCount;
    internal uint _padBeforeLayouts;
    internal IntPtr* pSetLayouts;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkDescriptorBufferInfo
{
    internal IntPtr buffer;
    internal ulong offset;
    internal ulong range;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkDescriptorImageInfo
{
    internal IntPtr sampler;
    internal IntPtr imageView;
    internal VkImageLayout imageLayout;
    internal uint _padTrailing;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkWriteDescriptorSet
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal IntPtr dstSet;
    internal uint dstBinding;
    internal uint dstArrayElement;
    internal uint descriptorCount;
    internal VkDescriptorType descriptorType;
    internal VkDescriptorImageInfo* pImageInfo;
    internal VkDescriptorBufferInfo* pBufferInfo;
    internal IntPtr pTexelBufferView;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkSamplerCreateInfo
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal uint flags;
    internal VkFilter magFilter;
    internal VkFilter minFilter;
    internal VkSamplerMipmapMode mipmapMode;
    internal VkSamplerAddressMode addressModeU;
    internal VkSamplerAddressMode addressModeV;
    internal VkSamplerAddressMode addressModeW;
    internal float mipLodBias;
    internal uint anisotropyEnable;
    internal float maxAnisotropy;
    internal uint compareEnable;
    internal VkCompareOp compareOp;
    internal float minLod;
    internal float maxLod;
    internal VkBorderColor borderColor;
    internal uint unnormalizedCoordinates;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkPushConstantRange
{
    internal VkShaderStageFlags stageFlags;
    internal uint offset;
    internal uint size;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkVertexInputBindingDescription
{
    internal uint binding;
    internal uint stride;
    internal VkVertexInputRate inputRate;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkVertexInputAttributeDescription
{
    internal uint location;
    internal uint binding;
    internal VkFormat format;
    internal uint offset;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkOffset3D
{
    internal int x;
    internal int y;
    internal int z;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkImageSubresourceLayers
{
    internal VkImageAspectFlags aspectMask;
    internal uint mipLevel;
    internal uint baseArrayLayer;
    internal uint layerCount;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkBufferImageCopy
{
    internal ulong bufferOffset;
    internal uint bufferRowLength;
    internal uint bufferImageHeight;
    internal VkImageSubresourceLayers imageSubresource;
    internal VkOffset3D imageOffset;
    internal VkExtent3D imageExtent;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkImageMemoryBarrier
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal VkAccessFlags srcAccessMask;
    internal VkAccessFlags dstAccessMask;
    internal VkImageLayout oldLayout;
    internal VkImageLayout newLayout;
    internal uint srcQueueFamilyIndex;
    internal uint dstQueueFamilyIndex;
    internal IntPtr image;
    internal VkImageSubresourceRange subresourceRange;
    internal uint _padTrailing;
}

[StructLayout(LayoutKind.Sequential)]
internal struct VkMemoryBarrier
{
    internal VkStructureType sType;
    internal IntPtr pNext;
    internal VkAccessFlags srcAccessMask;
    internal VkAccessFlags dstAccessMask;
}
