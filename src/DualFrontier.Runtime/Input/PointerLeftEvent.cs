namespace DualFrontier.Runtime.Input;

/// <summary>The pointer left the window, so nothing in it is pointed at any more. The next move says that it is back.</summary>
public sealed record PointerLeftEvent : IInputEvent;
