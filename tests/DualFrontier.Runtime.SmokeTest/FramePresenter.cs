using DualFrontier.Runtime.Graphics;

namespace DualFrontier.Runtime.SmokeTest;

/// <summary>
/// One frame in flight: acquire, record, submit, present, wait. Every scene draws through it, so there
/// is one place where a stale swapchain is replaced together with what depends on it.
/// </summary>
internal sealed class FramePresenter : IDisposable
{
    private readonly Runtime _runtime;
    private readonly VulkanCommandBuffer _commandBuffer;
    private readonly VulkanSemaphore _imageAvailable;
    private readonly PerImageSemaphores _renderFinished;
    private readonly VulkanFence _frameFence;

    /// <summary>How often acquire or present found the swapchain out of date.</summary>
    public int OutOfDateCount { get; private set; }

    public FramePresenter(Runtime runtime)
    {
        _runtime = runtime;
        _commandBuffer = runtime.GraphicsCommandPool.AllocateBuffer();
        _imageAvailable = new VulkanSemaphore(runtime.VulkanDevice);
        _renderFinished = new PerImageSemaphores(runtime.VulkanDevice, runtime.Swapchain.ImageCount);
        _frameFence = new VulkanFence(runtime.VulkanDevice);
    }

    /// <summary>
    /// Draws one frame with the commands <paramref name="record"/> writes for the acquired image index.
    /// False when the acquire found the swapchain out of date and nothing was drawn.
    /// </summary>
    public bool Draw(Action<VulkanCommandBuffer, int> record)
    {
        uint imageIndex = _runtime.Swapchain.AcquireNextImage(
            _imageAvailable.Handle, IntPtr.Zero, out bool acquireOutOfDate);
        if (acquireOutOfDate)
        {
            OutOfDateCount++;
            RecreateSwapchain();
            return false;
        }

        _commandBuffer.Reset();
        _commandBuffer.Begin();
        record(_commandBuffer, (int)imageIndex);
        _commandBuffer.End();

        IntPtr renderFinished = _renderFinished[imageIndex].Handle;
        _commandBuffer.SubmitTo(
            _runtime.VulkanDevice.GraphicsQueue,
            waitSemaphore: _imageAvailable.Handle,
            waitStage: VkPipelineStageFlagsPublic.ColorAttachmentOutput,
            signalSemaphore: renderFinished,
            fence: _frameFence);
        bool presentOutOfDate = _runtime.Swapchain.Present(
            _runtime.VulkanDevice.GraphicsQueue, renderFinished, imageIndex);

        // The submission was made whatever present reported, so its fence will signal.
        _frameFence.Wait();
        _frameFence.Reset();

        if (presentOutOfDate)
        {
            OutOfDateCount++;
            RecreateSwapchain();
        }
        return true;
    }

    /// <summary>
    /// Replaces the swapchain, the framebuffers over its views and the semaphores of its images, unless
    /// the window has closed and its surface may be gone.
    /// </summary>
    public void RecreateSwapchain()
    {
        if (!_runtime.Window.IsOpen)
        {
            return;
        }

        _runtime.VulkanDevice.WaitIdle();
        _runtime.Swapchain.Recreate((uint)_runtime.Window.Width, (uint)_runtime.Window.Height);
        _runtime.RecreateFramebuffersForSwapchain();
        _renderFinished.Resize(_runtime.Swapchain.ImageCount);
    }

    public void Dispose()
    {
        _runtime.VulkanDevice.WaitIdleForTeardown();
        _frameFence.Dispose();
        _renderFinished.Dispose();
        _imageAvailable.Dispose();
        _commandBuffer.Dispose();
    }
}
