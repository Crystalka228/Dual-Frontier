using System.Collections.Concurrent;
using DualFrontier.Runtime.Input;

namespace DualFrontier.Runtime.Window;

/// <summary>
/// The events of the window in the order they happened. The pump of the window fills it, and whoever drives
/// the frames has to empty it in every frame, because it has no limit. Looking into an empty queue allocates
/// nothing.
/// </summary>
public sealed class InputEventQueue
{
    private readonly ConcurrentQueue<IInputEvent> _events = new();

    public void Enqueue(IInputEvent evt) => _events.Enqueue(evt);

    public bool TryDequeue(out IInputEvent? evt) => _events.TryDequeue(out evt);

    public int Count => _events.Count;
}
