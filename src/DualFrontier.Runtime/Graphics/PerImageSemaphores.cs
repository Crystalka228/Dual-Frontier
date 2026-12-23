namespace DualFrontier.Runtime.Graphics;

/// <summary>
/// One binary semaphore per swapchain image, signalled by the submission that renders the image and
/// waited on by its present. One per image, because a present still pending on image A must not see
/// its semaphore reused by the frame that renders image B (VULKAN_SUBSTRATE section 5.3,
/// graphics-side frame synchronization).
/// </summary>
public sealed class PerImageSemaphores : IDisposable
{
    private readonly VulkanDevice _device;
    private VulkanSemaphore[] _semaphores;
    private bool _disposed;

    public int Count => _semaphores.Length;

    /// <summary>The semaphore of an acquired image index.</summary>
    public VulkanSemaphore this[uint imageIndex] => _semaphores[imageIndex];

    public PerImageSemaphores(VulkanDevice device, int imageCount)
    {
        ArgumentNullException.ThrowIfNull(device);
        _device = device;
        _semaphores = Create(imageCount);
    }

    /// <summary>
    /// Matches the set to a recreated swapchain, which may hold another number of images than the one
    /// before it. An unchanged count keeps the set. The device must be idle. A failure to create the
    /// new set leaves the old one in place.
    /// </summary>
    public void Resize(int imageCount)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (imageCount == _semaphores.Length)
        {
            return;
        }

        VulkanSemaphore[] old = _semaphores;
        _semaphores = Create(imageCount);
        DisposeAll(old);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        DisposeAll(_semaphores);
        _semaphores = Array.Empty<VulkanSemaphore>();
        _disposed = true;
    }

    private VulkanSemaphore[] Create(int imageCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(imageCount);
        return PrepareBeforeReclaim.Build(
            new int[imageCount],
            build: _ => new VulkanSemaphore(_device),
            reclaim: semaphore => semaphore.Dispose());
    }

    private static void DisposeAll(VulkanSemaphore[] semaphores)
    {
        foreach (VulkanSemaphore semaphore in semaphores)
        {
            semaphore.Dispose();
        }
    }
}
