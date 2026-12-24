namespace DualFrontier.Runtime.Window;

/// <summary>
/// A window: its life, its events and the Vulkan surface for it.
///
/// <para>
/// It shows no handle of the system. A surface needs other things on every window system, on Windows a module and
/// a window, on X11 a connection and a number, so the window makes the surface itself.
/// </para>
/// </summary>
public interface IWindow : IDisposable
{
    /// <summary>The width of the inside in pixels. Written by <see cref="PumpMessages"/>.</summary>
    int Width { get; }

    /// <summary>The height of the inside in pixels. Written by <see cref="PumpMessages"/>.</summary>
    int Height { get; }

    /// <summary>True from the construction until the window system says that the window was closed.</summary>
    bool IsOpen { get; }

    void Show();
    void Hide();

    /// <summary>
    /// Takes every event that waits for this window, writes <see cref="Width"/>, <see cref="Height"/> and
    /// <see cref="IsOpen"/>, and puts the input into the queue the window was made with. Call it once for each
    /// frame, on the thread that made the window. Without an event it allocates nothing.
    /// </summary>
    void PumpMessages();

    /// <summary>
    /// Makes a <c>VkSurfaceKHR</c> for this window. The caller owns it and destroys it before the window
    /// (<c>VulkanSurface</c>).
    /// </summary>
    /// <param name="instanceHandle">
    /// A living <c>VkInstance</c> with the surface extension of this window system, as <c>VulkanInstance</c>
    /// makes it.
    /// </param>
    /// <returns>The handle, never zero.</returns>
    /// <exception cref="InvalidOperationException">The window is not open, or the system made no surface.</exception>
    IntPtr CreateVulkanSurface(IntPtr instanceHandle);
}
