using System.Numerics;
using AwesomeAssertions;
using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Native.Vulkan;
using DualFrontier.Runtime.Sprite;
using Xunit;
using BatchSprite = DualFrontier.Runtime.Sprite.Sprite;

namespace DualFrontier.Runtime.Tests.Graphics;

/// <summary>The bytes of a picture are red, green, blue and alpha whatever the format of the image is.</summary>
public sealed class ImageReadbackTests
{
    [RequiresVulkanTheory]
    [InlineData(VkFormatPublic.R8G8B8A8_UNorm, 200, 100, 50)]
    [InlineData(VkFormatPublic.B8G8R8A8_UNorm, 200, 100, 50)]
    [InlineData(VkFormatPublic.R8G8B8A8_SRgb, 229, 168, 122)]
    [InlineData(VkFormatPublic.B8G8R8A8_SRgb, 229, 168, 122)]
    public void A_drawn_colour_reads_back_in_its_own_channels(VkFormatPublic format, int red, int green, int blue)
    {
        // An sRGB image stores the encoded colour, which is what the display shows. It is not decoded.
        using var target = new OffscreenSpriteTarget(format);
        using SpriteRenderer renderer = target.CreateRenderer(maxSpritesPerFrame: 1);

        uint[] pixels = target.Draw(renderer, new[] { Mark(target.CreateTexture(200, 100, 50)) });

        uint pixel = OffscreenSpriteTarget.PixelAt(pixels, Vector2.Zero);
        ((int)(pixel & 0xFF)).Should().BeCloseTo(red, 1);
        ((int)((pixel >> 8) & 0xFF)).Should().BeCloseTo(green, 1);
        ((int)((pixel >> 16) & 0xFF)).Should().BeCloseTo(blue, 1);
        (pixel >> 24).Should().Be(255);
    }

    [Fact]
    public void The_alpha_of_the_image_is_replaced_by_an_opaque_one()
    {
        uint[] redFirst = { 0x00332211, 0x80332211 };
        uint[] blueFirst = { 0x00332211, 0x80332211 };

        ImageReadback.ToOpaqueRgba(redFirst, blueFirst: false);
        ImageReadback.ToOpaqueRgba(blueFirst, blueFirst: true);

        redFirst.Should().Equal(0xFF332211, 0xFF332211);
        blueFirst.Should().Equal(0xFF112233, 0xFF112233);
    }

    [Theory]
    [InlineData(VkFormatPublic.R32_SFloat)]
    [InlineData((VkFormatPublic)64)]
    public void A_format_that_is_not_eight_bits_a_channel_is_refused(VkFormatPublic format)
    {
        Action act = () => ImageReadback.IsBlueFirst(format);

        act.Should().Throw<NotSupportedException>().WithMessage($"*{format}*");
    }

    [Theory]
    [InlineData(4096u, 4096u, true)]
    [InlineData(4097u, 4096u, false)]
    [InlineData(5000u, 3600u, false)]
    [InlineData(65_536u, 65_536u, false)]
    public void An_image_fits_up_to_the_largest_picture(uint width, uint height, bool fits)
        => ImageReadback.Fits(width, height).Should().Be(fits);

    /// <summary>The bound is stated apart from the allocator, so the two are held together here.</summary>
    [RequiresVulkanFact]
    public void The_allocator_has_room_for_the_largest_picture_and_no_more()
    {
        using var instance = new VulkanInstance(enableValidation: false);
        using var device = new VulkanDevice(instance);
        using var allocator = new MemoryAllocator(device);
        VulkanBuffer BufferFor(long pixels) => new(
            device, allocator, (ulong)pixels * 4,
            VkMemoryPropertyFlagsPublic.HostVisible | VkMemoryPropertyFlagsPublic.HostCoherent,
            VkBufferUsageFlagsPublic.TransferDst);

        BufferFor(ImageReadback.MaxPixels).Dispose();
        allocator.Reset();
        Action more = () => BufferFor(ImageReadback.MaxPixels + 1L).Dispose();

        more.Should().Throw<InvalidOperationException>().WithMessage("*exhausted*");
    }

    [RequiresVulkanFact]
    public void Reading_before_any_copy_is_refused()
    {
        using var instance = new VulkanInstance(enableValidation: false);
        using var device = new VulkanDevice(instance);
        using var readback = new ImageReadback(device);

        Action act = () => readback.Read();

        act.Should().Throw<InvalidOperationException>();
        readback.Buffer.Should().BeNull();
    }

    [RequiresVulkanFact]
    public void A_picture_of_another_size_replaces_the_memory_of_the_last_one()
    {
        const uint width = 2048;
        const uint height = 1024;
        using var instance = new VulkanInstance(enableValidation: false);
        using var device = new VulkanDevice(instance);
        using var allocator = new MemoryAllocator(device);
        using var pool = new VulkanCommandPool(device, device.GraphicsQueueFamilyIndex);
        using VulkanCommandBuffer commands = pool.AllocateBuffer();
        using var image = new VulkanImage(
            device, allocator, width, height, VkFormatPublic.R8G8B8A8_UNorm,
            VkImageUsageFlagsPublic.ColorAttachment | VkImageUsageFlagsPublic.TransferSrc,
            VkMemoryPropertyFlagsPublic.DeviceLocal);
        using var readback = new ImageReadback(device);

        // Side by side the buffers would need more than one block of the allocator.
        for (uint i = 0; i < 20; i++)
        {
            commands.Begin();
            readback.Record(
                commands, image.Handle, VkImageLayout.VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL,
                VkFormatPublic.R8G8B8A8_UNorm, width, height - i);
            commands.End();

            readback.Buffer!.Size.Should().Be((ulong)width * (height - i) * 4);
        }
    }

    private static BatchSprite Mark(SpriteTexture texture)
        => new(texture, AtlasRegion.Full, new SpriteTransform(
            Position: Vector2.Zero,
            Scale: Vector2.One,
            Rotation: 0f,
            TintRgba: SpriteVertex.WhiteTint));
}
