using System.Numerics;
using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Native.Vulkan;
using DualFrontier.Runtime.Sprite;
using DualFrontier.Runtime.Window;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Runtime.Tests.Sprite;

/// <summary>
/// Slot arithmetic and the submission guard of <see cref="VertexBufferRing"/>, on a real device: a mock
/// would not exercise the map and submit calls the guard stands on.
/// </summary>
public sealed class VertexBufferRingTests : IDisposable
{
    private readonly VulkanInstance _instance;
    private readonly VulkanDevice _device;
    private readonly MemoryAllocator _allocator;
    private readonly VulkanCommandPool _commandPool;

    public VertexBufferRingTests()
    {
        _instance = new VulkanInstance(enableValidation: false);
        _device = new VulkanDevice(_instance);
        _allocator = new MemoryAllocator(_device);
        _commandPool = new VulkanCommandPool(_device, _device.GraphicsQueueFamilyIndex);
    }

    public void Dispose()
    {
        _device.WaitIdle();
        _commandPool.Dispose();
        _allocator.Dispose();
        _device.Dispose();
        _instance.Dispose();
    }

    [RequiresVulkanFact]
    public void Constructor_With_Valid_Args_Computes_ChunkSize_Correctly()
    {
        using var ring = new VertexBufferRing(_device, _allocator, frameCount: 3, maxSpritesPerFrame: 100);
        ring.ChunkSize.Should().Be(8000UL);
        ring.FrameCount.Should().Be(3);
        ring.MaxSpritesPerFrame.Should().Be(100);
        ring.Handle.Should().NotBe(IntPtr.Zero);
    }

    [RequiresVulkanFact]
    public void Constructor_With_Zero_FrameCount_Throws()
    {
        Action act = () => new VertexBufferRing(_device, _allocator, frameCount: 0, maxSpritesPerFrame: 100);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [RequiresVulkanFact]
    public void Constructor_With_Zero_MaxSpritesPerFrame_Throws()
    {
        Action act = () => new VertexBufferRing(_device, _allocator, frameCount: 3, maxSpritesPerFrame: 0);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [RequiresVulkanFact]
    public void WriteSprite_Without_BeginFrame_Throws()
    {
        using var ring = new VertexBufferRing(_device, _allocator, frameCount: 3, maxSpritesPerFrame: 100);
        var v = new SpriteVertex(Vector2.Zero, Vector2.Zero, 0);
        Action act = () => ring.WriteSprite(v, v, v, v);
        act.Should().Throw<InvalidOperationException>();
    }

    [RequiresVulkanFact]
    public void EndFrame_Without_BeginFrame_Throws()
    {
        using var ring = new VertexBufferRing(_device, _allocator, frameCount: 3, maxSpritesPerFrame: 100);
        using VulkanCommandBuffer commands = _commandPool.AllocateBuffer();
        Action act = () => ring.EndFrame(commands);
        act.Should().Throw<InvalidOperationException>();
    }

    [RequiresVulkanFact]
    public void BeginFrame_Twice_Without_EndFrame_Throws()
    {
        using var ring = new VertexBufferRing(_device, _allocator, frameCount: 3, maxSpritesPerFrame: 100);
        ring.BeginFrame(0);

        Action act = () => ring.BeginFrame(1);
        act.Should().Throw<InvalidOperationException>();
    }

    [RequiresVulkanFact]
    public void WriteSprite_Within_Capacity_Succeeds()
    {
        using var ring = new VertexBufferRing(_device, _allocator, frameCount: 3, maxSpritesPerFrame: 10);
        ring.BeginFrame(0);
        var v = new SpriteVertex(Vector2.Zero, Vector2.Zero, 0);
        for (int i = 0; i < 10; i++)
        {
            ring.WriteSprite(v, v, v, v);
        }
        ring.SpritesSubmittedThisFrame.Should().Be(10);
    }

    [RequiresVulkanFact]
    public void WriteSprite_Beyond_Capacity_Throws()
    {
        using var ring = new VertexBufferRing(_device, _allocator, frameCount: 3, maxSpritesPerFrame: 5);
        ring.BeginFrame(0);
        var v = new SpriteVertex(Vector2.Zero, Vector2.Zero, 0);
        for (int i = 0; i < 5; i++)
        {
            ring.WriteSprite(v, v, v, v);
        }

        Action act = () => ring.WriteSprite(v, v, v, v);
        act.Should().Throw<InvalidOperationException>();
    }

    [RequiresVulkanFact]
    public void EndFrame_Returns_Correct_Chunk_Offset_For_Each_Frame()
    {
        using var ring = new VertexBufferRing(_device, _allocator, frameCount: 3, maxSpritesPerFrame: 10);
        using VulkanCommandBuffer commands = _commandPool.AllocateBuffer();

        ulong[] offsets = new ulong[4];
        for (uint frame = 0; frame < offsets.Length; frame++)
        {
            commands.Begin();
            ring.BeginFrame(frame);
            offsets[frame] = ring.EndFrame(commands);
            commands.End();
        }

        offsets.Should().Equal(0UL, ring.ChunkSize, 2 * ring.ChunkSize, 0UL);
    }

    [RequiresVulkanFact]
    public void Use_After_Dispose_Throws()
    {
        var ring = new VertexBufferRing(_device, _allocator, frameCount: 3, maxSpritesPerFrame: 10);
        ring.Dispose();
        Action act = () => ring.BeginFrame(0);
        act.Should().Throw<ObjectDisposedException>();
    }

    [RequiresVulkanFact]
    public void A_slot_whose_batch_is_not_submitted_refuses_a_new_frame()
    {
        using var ring = NewRing();
        using VulkanCommandBuffer commands = _commandPool.AllocateBuffer();
        RecordBatch(ring, frameIndex: 0, commands);

        Action sameIndex = () => ring.BeginFrame(0);
        Action sameSlot = () => ring.BeginFrame((uint)ring.FrameCount);

        sameIndex.Should().Throw<InvalidOperationException>().WithMessage("*slot 0*not submitted*");
        sameSlot.Should().Throw<InvalidOperationException>("another index of the same slot overwrites it too");
    }

    [RequiresVulkanFact]
    public void Another_slot_stays_open_while_a_batch_awaits_submission()
    {
        using var ring = NewRing();
        using VulkanCommandBuffer commands = _commandPool.AllocateBuffer();
        RecordBatch(ring, frameIndex: 0, commands);

        Action act = () => ring.BeginFrame(1);
        act.Should().NotThrow();
        ring.EndFrame(commands);
    }

    [RequiresVulkanFact]
    public void Submission_frees_the_slot()
    {
        using var ring = NewRing();
        using VulkanCommandBuffer commands = _commandPool.AllocateBuffer();
        using var fence = new VulkanFence(_device);
        RecordBatch(ring, frameIndex: 0, commands);
        commands.SubmitTo(_device.GraphicsQueue, fence: fence);
        fence.Wait();

        Action act = () => ring.BeginFrame(0);
        act.Should().NotThrow("an acquire may return the image just presented");
        ring.EndFrame(commands);
    }

    [RequiresVulkanFact]
    public void A_later_batch_of_the_same_command_buffer_is_guarded_again()
    {
        // Submission is per recording. A guard that only asked "was this buffer ever submitted"
        // would pass every other test here and leave the second frame unprotected.
        using var ring = NewRing();
        using VulkanCommandBuffer commands = _commandPool.AllocateBuffer();
        using var fence = new VulkanFence(_device);
        RecordBatch(ring, frameIndex: 0, commands);
        commands.SubmitTo(_device.GraphicsQueue, fence: fence);
        fence.Wait();
        RecordBatch(ring, frameIndex: 0, commands);

        Action act = () => ring.BeginFrame(0);
        act.Should().Throw<InvalidOperationException>();
    }

    [RequiresVulkanFact]
    public void Discarding_the_recording_frees_the_slot()
    {
        using var ring = NewRing();
        VulkanCommandBuffer reset = _commandPool.AllocateBuffer();
        VulkanCommandBuffer begunAgain = _commandPool.AllocateBuffer();
        VulkanCommandBuffer disposed = _commandPool.AllocateBuffer();
        RecordBatch(ring, frameIndex: 0, reset);
        RecordBatch(ring, frameIndex: 1, begunAgain);
        RecordBatch(ring, frameIndex: 2, disposed);

        reset.Reset();
        begunAgain.Begin();
        disposed.Dispose();

        foreach (uint frameIndex in new uint[] { 0, 1, 2 })
        {
            Action act = () => ring.BeginFrame(frameIndex);
            act.Should().NotThrow($"nothing can draw the old batch of slot {frameIndex} any more");
            ring.EndFrame(begunAgain);
        }
    }

    private VertexBufferRing NewRing()
        => new(_device, _allocator, frameCount: 3, maxSpritesPerFrame: 16);

    private static void RecordBatch(VertexBufferRing ring, uint frameIndex, VulkanCommandBuffer commands)
    {
        commands.Begin();
        ring.BeginFrame(frameIndex);
        ring.EndFrame(commands);
        commands.End();
    }
}
