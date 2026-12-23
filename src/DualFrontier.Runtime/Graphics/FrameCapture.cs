using System.Diagnostics.CodeAnalysis;
using DualFrontier.Runtime.Native.Vulkan;

namespace DualFrontier.Runtime.Graphics;

/// <summary>
/// Pictures of the window, on request. The frame loop calls <see cref="Record"/> between the end of
/// the render pass and the end of the command buffer, because after present the image is no longer the
/// application's, and <see cref="Collect"/> once the frame's fence has signalled. A request waits
/// until a frame is both drawn and collected, and while the window is too large for a picture
/// (<see cref="MaxPixels"/>). All members belong to the render thread.
/// </summary>
public sealed class FrameCapture : IDisposable
{
    /// <summary>A window of more pixels than this is drawn and not copied.</summary>
    public const int MaxPixels = ImageReadback.MaxPixels;

    private readonly VulkanSwapchain _swapchain;
    private readonly ImageReadback _readback;

    private VulkanCommandBuffer? _recordedInto;
    private ulong _recording;
    private int _recordedWidth;
    private int _recordedHeight;
    private long _frameNumber;
    private CapturedFrame? _picture;

    /// <summary>True from <see cref="Request"/> until the picture it asked for is collected.</summary>
    public bool IsRequested { get; private set; }

    /// <summary>The memory held between pictures; null until the first one is recorded.</summary>
    internal VulkanBuffer? Buffer => _readback.Buffer;

    /// <param name="device">The device of <paramref name="swapchain"/>.</param>
    /// <param name="swapchain">
    /// Made readable at its creation; its format must be 8-bit RGBA or BGRA. It stays the caller's and
    /// may be recreated between frames.
    /// </param>
    public FrameCapture(VulkanDevice device, VulkanSwapchain swapchain)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(swapchain);
        _ = ImageReadback.IsBlueFirst(swapchain.Format);
        _swapchain = swapchain;
        _readback = new ImageReadback(device);
    }

    /// <summary>
    /// Asks for a picture of the next frame that reaches the display. A second request before that is
    /// the same request. A picture that nobody has taken is dropped, being older than the request.
    /// </summary>
    public void Request()
    {
        IsRequested = true;
        _picture = null;
    }

    /// <summary>
    /// Counts the frame and, when a picture was asked for, records its copy. Call it for every frame,
    /// with the one before it finished on the GPU.
    /// </summary>
    public void Record(VulkanCommandBuffer commandBuffer, int imageIndex)
    {
        ArgumentNullException.ThrowIfNull(commandBuffer);
        _frameNumber++;

        // A copy whose frame was never collected is worth nothing now.
        _recordedInto = null;
        if (!IsRequested || !ImageReadback.Fits(_swapchain.Width, _swapchain.Height))
        {
            return;
        }

        _readback.Record(
            commandBuffer,
            _swapchain.Images[imageIndex].ImageHandle,
            VkImageLayout.VK_IMAGE_LAYOUT_PRESENT_SRC_KHR,
            _swapchain.Format,
            _swapchain.Width,
            _swapchain.Height);
        _recordedInto = commandBuffer;
        _recording = commandBuffer.Recording;
        _recordedWidth = (int)_swapchain.Width;
        _recordedHeight = (int)_swapchain.Height;
    }

    /// <summary>
    /// Reads the picture of the frame just recorded, if it holds one. Call it after the frame's fence;
    /// do not call it for a frame that may not have been shown, and the next frame takes the request.
    /// </summary>
    public void Collect()
    {
        if (_recordedInto is null)
        {
            return;
        }
        if (_recordedInto.AwaitsSubmission(_recording))
        {
            throw new InvalidOperationException(
                "The frame that holds the picture was not submitted. Submit it and wait for its fence first.");
        }

        _picture = new CapturedFrame(_recordedWidth, _recordedHeight, _readback.Read(), _frameNumber);
        _recordedInto = null;
        IsRequested = false;
    }

    /// <summary>Hands over the last collected picture, once.</summary>
    public bool TryTake([NotNullWhen(true)] out CapturedFrame? picture)
    {
        picture = _picture;
        _picture = null;
        return picture is not null;
    }

    public void Dispose() => _readback.Dispose();
}
