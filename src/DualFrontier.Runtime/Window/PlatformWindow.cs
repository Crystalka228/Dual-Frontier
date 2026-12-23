using DualFrontier.Core.Interop;
using DualFrontier.Runtime.Input;

namespace DualFrontier.Runtime.Window;

/// <summary>
/// Selects the windowing backend for the running host. No other code of the runtime names a concrete
/// window type.
/// </summary>
public static class PlatformWindow
{
    /// <exception cref="CannotStartException">
    /// No backend exists for the running host, or the backend cannot open a window on it.
    /// </exception>
    public static IWindow Create(WindowOptions options, InputEventQueue inputQueue)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(inputQueue);

        if (OperatingSystem.IsWindows())
        {
            return new Win32Window(options, inputQueue);
        }
        if (OperatingSystem.IsLinux())
        {
            // A Wayland session is reached through XWayland.
            return new XcbWindow(options, inputQueue);
        }

        throw new CannotStartException(
            $"the game has no window for this operating system ({Environment.OSVersion})",
            "start it on Linux or Windows");
    }
}
