using System;
using System.Threading;
using System.Threading.Tasks;
using DualFrontier.Core.Interop;

namespace DualFrontier.Application.Loop;

/// <summary>
/// The managed side of the К-L18 quiescent state: sets the native sim-paused
/// flag and asks whether the pipeline slots are quiescent
/// (SCHEDULER_ARCHITECTURE section 4.2, graph rebuild under quiescence). The
/// shutdown transaction uses <see cref="IsPipelineQuiescent"/> for its fence.
/// </summary>
public sealed class SimulationStateController
{
    /// <summary>
    /// The wait of <see cref="WaitForQuiescenceAsync"/> when none is given.
    /// </summary>
    public static readonly TimeSpan DefaultQuiescenceTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The time between two checks while waiting: about a third of a simulation
    /// tick.
    /// </summary>
    public static readonly TimeSpan DefaultQuiescencePollInterval = TimeSpan.FromMilliseconds(10);

    private readonly Action<bool>? _onPausedChanged;
    private readonly Func<bool>? _isPipelineQuiescent;

    /// <summary>
    /// <paramref name="onPausedChanged"/> hears each pause and resume.
    /// <paramref name="isPipelineQuiescentOverride"/> replaces the native query;
    /// null asks <see cref="PipelineSlotInterop"/>.
    /// </summary>
    public SimulationStateController(
        Action<bool>? onPausedChanged = null,
        Func<bool>? isPipelineQuiescentOverride = null)
    {
        _onPausedChanged = onPausedChanged;
        _isPipelineQuiescent = isPipelineQuiescentOverride;
    }

    /// <summary>
    /// Sets the native sim-paused flag, which the native mod unload requires
    /// (К-L18), and calls the pause delegate.
    /// </summary>
    public Task PauseAsync()
    {
        ModUnloadInterop.SetSimPaused(true);
        _onPausedChanged?.Invoke(true);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Clears the native sim-paused flag and calls the pause delegate.
    /// </summary>
    public Task ResumeAsync()
    {
        ModUnloadInterop.SetSimPaused(false);
        _onPausedChanged?.Invoke(false);
        return Task.CompletedTask;
    }

    /// <summary>
    /// True when the pipeline is not initialised, or no slot has compute in flight
    /// (К-L18).
    /// </summary>
    public bool IsPipelineQuiescent()
    {
        if (_isPipelineQuiescent is not null) return _isPipelineQuiescent();
        // No pipeline means no compute in flight.
        if (PipelineSlotInterop.GetDepth() == 0) return true;
        return PipelineSlotInterop.IsQuiescent();
    }

    /// <summary>
    /// Polls <see cref="IsPipelineQuiescent"/> until it is true or the timeout
    /// elapses, and returns whether it became true.
    /// </summary>
    public async Task<bool> WaitForQuiescenceAsync(
        TimeSpan? timeout = null,
        TimeSpan? pollInterval = null,
        CancellationToken cancellationToken = default)
    {
        TimeSpan effectiveTimeout = timeout ?? DefaultQuiescenceTimeout;
        TimeSpan effectivePoll = pollInterval ?? DefaultQuiescencePollInterval;

        if (effectiveTimeout < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(timeout), "Must be non-negative.");
        if (effectivePoll <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(pollInterval), "Must be positive.");

        DateTime deadline = DateTime.UtcNow + effectiveTimeout;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsPipelineQuiescent()) return true;
            if (DateTime.UtcNow >= deadline) return false;
            await Task.Delay(effectivePoll, cancellationToken).ConfigureAwait(false);
        }
    }
}

/// <summary>
/// For a caller that turns a false from
/// <see cref="SimulationStateController.WaitForQuiescenceAsync"/> into an
/// exception.
/// </summary>
public sealed class PipelineQuiescenceTimeoutException : Exception
{
    public PipelineQuiescenceTimeoutException(string message) : base(message) { }
}
