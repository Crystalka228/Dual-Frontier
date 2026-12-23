using AwesomeAssertions;
using DualFrontier.Runtime.Diagnostic;
using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Sprite;
using Xunit;

namespace DualFrontier.Runtime.Tests.Sprite;

/// <summary>
/// The validation layer writes to the log of the layer created last, so a test that reads a log
/// runs while no other test does.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ValidationLogCollection
{
    public const string Name = "validation log";
}

/// <summary>
/// What a failed construction of <see cref="SpriteRenderer"/> leaves on the device. The caller gets
/// no renderer to dispose, and the validation layer names what is alive when a device goes.
/// </summary>
[Collection(ValidationLogCollection.Name)]
public sealed class SpriteRendererConstructionTests
{
    // A vertex ring of this many sprites, 80 bytes each, leaves no room in a block of the
    // allocator for the indices.
    private const int SpritesThatFillABlock = 838_860;
    private const ulong RingBytes = SpritesThatFillABlock * 80UL;
    private const ulong IndexBytes =
        (ulong)SpriteIndexBuffer.MaxUint16Quads * SpriteIndexBuffer.IndicesPerQuad * sizeof(ushort);

    [RequiresVulkanValidationFact]
    public void A_renderer_that_fails_after_its_vertex_ring_releases_the_ring()
    {
        int bufferLeftAlive = OrphansAfter((target, allocator) => HostBuffer(target, allocator, IndexBytes));
        bufferLeftAlive.Should().Be(1, "the layer reports a buffer nothing destroyed");

        int failedRenderer = OrphansAfter((target, allocator) =>
        {
            Action construct = () => new SpriteRenderer(
                target.Device, allocator, target.Pipeline,
                swapchainImageCount: 1, maxSpritesPerFrame: SpritesThatFillABlock);
            construct.Should().Throw<InvalidOperationException>().WithMessage("*bumper exhausted*");
        });

        failedRenderer.Should().Be(0);
    }

    [RequiresVulkanValidationFact]
    public void A_buffer_and_an_image_that_are_refused_memory_destroy_themselves()
    {
        int orphans = OrphansAfter((target, allocator) =>
        {
            using VulkanBuffer full = HostBuffer(target, allocator, RingBytes);
            Action buffer = () => HostBuffer(target, allocator, IndexBytes);
            buffer.Should().Throw<InvalidOperationException>();

            // 5,000 x 5,000 pixels of 4 bytes are more than one block of the allocator.
            Action image = () => new VulkanImage(
                target.Device, allocator, 5_000, 5_000,
                VkFormatPublic.R8G8B8A8_UNorm, VkImageUsageFlagsPublic.Sampled,
                VkMemoryPropertyFlagsPublic.DeviceLocal);
            image.Should().Throw<InvalidOperationException>();
        });

        orphans.Should().Be(0);
    }

    private static VulkanBuffer HostBuffer(OffscreenSpriteTarget target, MemoryAllocator allocator, ulong size)
        => new(
            target.Device, allocator, size,
            VkMemoryPropertyFlagsPublic.HostVisible | VkMemoryPropertyFlagsPublic.HostCoherent,
            VkBufferUsageFlagsPublic.VertexBuffer);

    private static int OrphansAfter(Action<OffscreenSpriteTarget, MemoryAllocator> act)
    {
        ValidationLog log;
        using (var target = new OffscreenSpriteTarget(enableValidation: true))
        using (var allocator = new MemoryAllocator(target.Device))
        {
            log = target.Log!;
            act(target, allocator);
        }
        return log.Snapshot().Count(m => m.Message.Contains("VUID-vkDestroyDevice-device-05137"));
    }
}
