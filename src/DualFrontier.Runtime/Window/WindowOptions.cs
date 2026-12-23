namespace DualFrontier.Runtime.Window;

/// <summary>
/// What <see cref="PlatformWindow.Create"/> needs to open a window. The size is a request: the
/// window system may give another, and <see cref="IWindow"/> reports the actual one.
/// </summary>
public sealed record WindowOptions
{
    public string Title { get; init; } = "Dual Frontier";
    public int Width { get; init; } = 1280;
    public int Height { get; init; } = 720;
}
