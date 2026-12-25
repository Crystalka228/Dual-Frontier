using System.Collections.Generic;
using System.Threading;

namespace DualFrontier.Application.Loop;

/// <summary>
/// What other threads ask of the simulation thread: to stand still, and to run work between two
/// ticks. Every member but <see cref="TakeNext"/> may be called from any thread.
///
/// <para>
/// Both questions share one word, <see cref="Signals"/>, so that the loop finds out with one volatile
/// read that nobody asks anything. The lock guards the queue alone; it is taken only when there is
/// work, and no work runs under it (CONCURRENCY_AND_MEMORY_MODEL section 5.2, laws).
/// </para>
/// </summary>
internal sealed class SimulationRequests
{
    /// <summary>The bits of <see cref="Signals"/> that hold the pause.</summary>
    internal const int AnyPause =
        (int)(PauseOwners.Bridge | PauseOwners.Engine | PauseOwners.Focus | PauseOwners.Screen);

    /// <summary>
    /// The bit of <see cref="Signals"/> that says that the queue is not empty. It must be none of
    /// <see cref="AnyPause"/>: taking the last work clears it.
    /// </summary>
    internal const int WorkWaiting = 16;

    private readonly object _lock = new();
    private readonly Queue<SimulationWork> _work = new();
    private bool _closed;
    private volatile int _signals;

    /// <summary><see cref="AnyPause"/> and <see cref="WorkWaiting"/>; 0 when nobody asks anything.</summary>
    public int Signals => _signals;

    /// <summary>Who holds the pause.</summary>
    public PauseOwners PauseOwners => (PauseOwners)(_signals & AnyPause);

    /// <summary>Takes the hold of one owner.</summary>
    public void Hold(PauseOwners owner) => Interlocked.Or(ref _signals, (int)owner);

    /// <summary>Releases the hold of one owner. True when it was held.</summary>
    public bool Release(PauseOwners owner) =>
        (Interlocked.And(ref _signals, ~(int)owner) & (int)owner) != 0;

    /// <summary>Queues work, or refuses it when the loop has shut down.</summary>
    public void Post(SimulationWork work)
    {
        lock (_lock)
        {
            if (!_closed)
            {
                _work.Enqueue(work);
                Interlocked.Or(ref _signals, WorkWaiting);
                return;
            }
        }
        work.Refuse();
    }

    /// <summary>
    /// The next work that nobody has withdrawn, now begun; null when there is none. For the
    /// simulation thread.
    /// </summary>
    public SimulationWork? TakeNext()
    {
        lock (_lock)
        {
            while (_work.TryDequeue(out SimulationWork? work))
            {
                if (_work.Count == 0)
                    Interlocked.And(ref _signals, ~WorkWaiting);
                if (work.TryBegin())
                    return work;
            }
            return null;
        }
    }

    /// <summary>Refuses what waits and everything that is posted from now on.</summary>
    public void Close()
    {
        SimulationWork[] waiting;
        lock (_lock)
        {
            _closed = true;
            waiting = _work.ToArray();
            _work.Clear();
            Interlocked.And(ref _signals, ~WorkWaiting);
        }

        foreach (SimulationWork work in waiting)
            work.Refuse();
    }
}
