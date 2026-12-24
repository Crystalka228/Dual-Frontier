using DualFrontier.Runtime.Window;

namespace DualFrontier.Runtime;

/// <summary>
/// What <see cref="Runtime.Create"/> composes. It is read once, there: nothing in it can be switched
/// on a running runtime.
/// </summary>
public sealed record RuntimeOptions
{
    public WindowOptions Window { get; init; } = new();

    /// <summary>
    /// Loads the Khronos validation layer and collects its messages in
    /// <see cref="Graphics.ValidationLayer"/>. Creation fails where the layer is not installed.
    /// The default follows the build (VULKAN_SUBSTRATE section 2.1, instance).
    /// </summary>
    public bool EnableValidationLayer { get; init; }
#if DEBUG
        = true;
#else
        = false;
#endif

    /// <summary>
    /// Makes the pictures of the window readable through <see cref="Runtime.FrameCapture"/>. Creation
    /// fails on a surface whose images cannot be copied from. Off, the swapchain asks for no more than
    /// drawing and nothing of the capture exists.
    /// </summary>
    public bool EnableFrameCapture { get; init; }

    /// <summary>
    /// The asset root. A relative one is looked for from <see cref="AssetSearchStart"/> upwards
    /// (<see cref="Assets.AssetManager"/>).
    /// </summary>
    public string AssetsDirectory { get; init; } = "assets";

    /// <summary>
    /// Where the search for a relative asset root begins; null is the directory of the program. A game
    /// passes the directory of its manifest, so that it does not run on the assets of another one.
    /// </summary>
    public string? AssetSearchStart { get; init; }

    /// <summary>
    /// Receives a line that the runtime has to say, such as a failure its teardown goes on after; null
    /// means standard error. It must not throw. The runtime does not know the log of the engine, so the host
    /// hands it in.
    /// </summary>
    public Action<string>? Log { get; init; }
}
