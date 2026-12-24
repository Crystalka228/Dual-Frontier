namespace DualFrontier.Runtime.Input;

/// <summary>
/// The inside of the window has another size, in pixels, and it is not empty. The renderer does not wait for
/// this event: it reads <c>IWindow.Width</c> and <c>Height</c> when the swapchain is out of date.
/// </summary>
public sealed record WindowResizeEvent(int NewWidth, int NewHeight) : IInputEvent;
