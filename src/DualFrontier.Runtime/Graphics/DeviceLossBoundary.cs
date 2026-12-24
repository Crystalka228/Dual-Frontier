namespace DualFrontier.Runtime.Graphics;

/// <summary>
/// Runs a frame and ends the process when the Vulkan device is lost in it
/// (ENGINE_LIFECYCLE_AND_TRANSACTIONS section 4, the device-lost class). There is no recovery:
/// everything on the device is gone, and nothing rebuilds it.
/// </summary>
public sealed class DeviceLossBoundary
{
    private readonly Action<DeviceLostDiagnostic>? _onDeviceLost;
    private readonly Action? _beforeTheEnd;

    /// <param name="onDeviceLost">
    /// Test seam: replaces the end of the process. Production passes <see langword="null"/>.
    /// </param>
    /// <param name="beforeTheEnd">
    /// Called right before the process ends. The host puts out there what its log still holds.
    /// </param>
    public DeviceLossBoundary(Action<DeviceLostDiagnostic>? onDeviceLost = null, Action? beforeTheEnd = null)
    {
        _onDeviceLost = onDeviceLost;
        _beforeTheEnd = beforeTheEnd;
    }

    /// <summary>
    /// Runs <paramref name="frame"/>. A <see cref="DeviceLostException"/> ends the process with a
    /// diagnostic that carries <paramref name="frameIndex"/>; any other exception reaches the caller.
    /// </summary>
    public void RunGuarded(long frameIndex, Action frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        try
        {
            frame();
        }
        catch (DeviceLostException ex)
        {
            var diagnostic = new DeviceLostDiagnostic(ex.Context, frameIndex);
            if (_onDeviceLost is { } onLost)
            {
                onLost(diagnostic);
                return;
            }

            // It writes the message and the exception to standard error. No release step runs
            // (RESOURCE_OWNERSHIP_AND_LIFETIME section 4.2, device loss).
            _beforeTheEnd?.Invoke();
            Environment.FailFast(diagnostic.Describe(), ex);
        }
    }
}
