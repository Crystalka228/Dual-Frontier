using AwesomeAssertions;
using DualFrontier.Runtime.Diagnostic;
using DualFrontier.Runtime.Graphics;
using Xunit;

namespace DualFrontier.Runtime.Tests.Graphics;

public sealed class ValidationLayerTests
{
    [RequiresVulkanValidationFact]
    public void Each_layer_logs_the_messages_of_its_own_instance()
    {
        ValidationLog older;
        ValidationLog newer;
        using (var first = new OffscreenSpriteTarget(enableValidation: true))
        using (var allocator = new MemoryAllocator(first.Device))
        {
            using var second = new OffscreenSpriteTarget(enableValidation: true);
            older = first.Log!;
            newer = second.Log!;

            // Left alive on purpose: the layer names it when the first device goes.
            _ = new VulkanBuffer(
                first.Device, allocator, 64,
                VkMemoryPropertyFlagsPublic.HostVisible | VkMemoryPropertyFlagsPublic.HostCoherent,
                VkBufferUsageFlagsPublic.VertexBuffer);
        }

        older.Snapshot().Should().Contain(m => m.Message.Contains("VUID-vkDestroyDevice-device-05137"));
        newer.Snapshot().Should().BeEmpty();
    }
}
