using System;
using System.Threading;
using System.Threading.Tasks;

namespace DualFrontier.Application.Loop;

/// <summary>
/// One piece of work for the simulation thread, as its sender holds it. It ends in exactly one way:
/// it runs, or its sender withdraws it, or the shutdown refuses it.
/// </summary>
internal abstract class SimulationWork
{
    private const int Waiting = 0;
    private const int Begun = 1;
    private const int Dropped = 2;

    private int _phase = Waiting;

    /// <summary>
    /// Takes the work back, for a sender that will wait no longer. True means that it has not run
    /// and never will; false means that it has begun, so the answer comes. Any thread may call it.
    /// </summary>
    public bool TryWithdraw()
    {
        if (Leave(Dropped))
            Cancel();
        return Volatile.Read(ref _phase) == Dropped;
    }

    /// <summary>Claims the work for the simulation thread. False when it was withdrawn.</summary>
    internal bool TryBegin() => Leave(Begun);

    /// <summary>Tells the sender that the loop has shut down.</summary>
    internal void Refuse()
    {
        if (Leave(Dropped))
            Fail(new SimulationClosedException());
    }

    /// <summary>Runs work that was begun. A throw goes to the sender and not to the caller.</summary>
    internal abstract void Run();

    protected abstract void Fail(Exception failure);

    protected abstract void Cancel();

    private bool Leave(int next) => Interlocked.CompareExchange(ref _phase, next, Waiting) == Waiting;
}

/// <summary>Work with a result.</summary>
internal sealed class SimulationWork<T> : SimulationWork
{
    private readonly Func<T> _body;

    // Without the option the code that waits for the answer would run inside the completing call: on
    // the simulation thread, or inside the shutdown fence.
    private readonly TaskCompletionSource<T> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal SimulationWork(Func<T> body)
        => _body = body ?? throw new ArgumentNullException(nameof(body));

    /// <summary>
    /// The answer: the result, or the exception the work threw. A
    /// <see cref="SimulationClosedException"/> means that the shutdown came first, and a cancelled
    /// task that the work was withdrawn; it has not run then.
    /// </summary>
    public Task<T> Completion => _completion.Task;

    internal override void Run()
    {
        try
        {
            _completion.TrySetResult(_body());
        }
        catch (Exception ex)
        {
            _completion.TrySetException(ex);
        }
    }

    protected override void Fail(Exception failure) => _completion.TrySetException(failure);

    protected override void Cancel() => _completion.TrySetCanceled();
}

/// <summary>The loop has begun to shut down, so the work did not run.</summary>
internal sealed class SimulationClosedException : InvalidOperationException
{
    public SimulationClosedException()
        : base("The simulation loop is shutting down; the work did not run.") { }
}
