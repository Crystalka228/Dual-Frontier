using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using DualFrontier.Application.Bus;
using DualFrontier.Application.Modding;
using DualFrontier.Application.Scheduler;
using DualFrontier.Core.Bus;
using DualFrontier.Core.Diagnostics;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Scheduling;

namespace DualFrontier.Application.Loop;

/// <summary>
/// The steps of the shutdown transaction, in the order <see cref="EngineSession.Close"/> takes
/// them. A test records them through <see cref="ShutdownTransactionHooks.OnStep"/>.
/// </summary>
internal enum ShutdownStep
{
    FencePassed,
    DeferredDropped,
    ModsUnloaded,
    SharedModsReleased,
    NativeSchedulerCleared,
    NativeBusCleared,
    WorldDisposed,
    Aborted,
}

/// <summary>
/// Why the shutdown was aborted: the fence was missed, or the world refused its destruction after a
/// passed fence (К-L20).
/// </summary>
/// <param name="ThreadStopped">Whether the simulation thread ended within the deadline.</param>
/// <param name="PipelineQuiescent">Whether the compute pipeline became quiescent within the deadline.</param>
/// <param name="FenceDeadline">The deadline of the whole fence.</param>
/// <param name="WorldBusy">True when the world refused; the fence had passed then.</param>
/// <param name="ActiveSpans">Component spans still leased when the world refused.</param>
/// <param name="ActiveBatches">Write batches still open when the world refused.</param>
internal sealed record ShutdownAbortReport(
    bool ThreadStopped,
    bool PipelineQuiescent,
    TimeSpan FenceDeadline,
    bool WorldBusy = false,
    int ActiveSpans = 0,
    int ActiveBatches = 0)
{
    /// <summary>The report of a world that refused after a passed fence.</summary>
    public static ShutdownAbortReport ForBusyWorld(int activeSpans, int activeBatches, TimeSpan fenceDeadline)
        => new(ThreadStopped: true, PipelineQuiescent: true, fenceDeadline,
               WorldBusy: true, ActiveSpans: activeSpans, ActiveBatches: activeBatches);

    public string Describe() =>
        WorldBusy
            ? $"EngineSession shutdown ABORTED at S7 (checked world-destroy REFUSED): {ActiveSpans} span(s) and " +
              $"{ActiveBatches} write-batch(es) still outstanding AFTER a passed fence -- a К-L20 quiescence-invariant " +
              "violation (live borrows despite proven quiescence). Failing fast WITHOUT forcing teardown; a forced destroy " +
              "here would be use-after-free (RESOURCE_OWNERSHIP_AND_LIFETIME section 6.2; К-L20)."
            : $"EngineSession shutdown fence FAILED (thread stopped={ThreadStopped}, pipeline quiescent={PipelineQuiescent}, " +
              $"deadline={FenceDeadline}); aborting WITHOUT native teardown -- dismantling native state under a live simulation " +
              "thread is worse than leaking on abort (CONCURRENCY_AND_MEMORY_MODEL section 6.2; К-L20).";
}

/// <summary>
/// Test seams of the shutdown transaction. Production passes none, and each one left null keeps the
/// real behaviour.
/// </summary>
internal sealed class ShutdownTransactionHooks
{
    /// <summary>Replaces <see cref="EngineSession.DefaultFenceDeadline"/>.</summary>
    public TimeSpan? FenceDeadline { get; init; }

    /// <summary>Replaces the clock that measures the fence.</summary>
    public TimeProvider? Clock { get; init; }

    /// <summary>Replaces the stop and join of the simulation thread.</summary>
    public Func<TimeSpan, bool>? SimFenceOverride { get; init; }

    /// <summary>Replaces the question whether the compute pipeline is quiescent.</summary>
    public Func<bool>? PipelineQuiescentOverride { get; init; }

    /// <summary>Replaces the end of the process on an abort.</summary>
    public Action<ShutdownAbortReport>? OnAbort { get; init; }

    /// <summary>Hears each step when it is done.</summary>
    public Action<ShutdownStep>? OnStep { get; init; }

    /// <summary>Replaces the checked destruction of the world.</summary>
    public Func<WorldTeardownResult>? WorldTeardownOverride { get; init; }

    /// <summary>Replaces the log of the process.</summary>
    public EngineLog? Log { get; init; }
}

/// <summary>
/// One running game: owns the native world, the bus bridge, the domain buses, the mod pipeline and
/// the loop, and releases them as one transaction. It names engine types only
/// (GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY, rule B-5); <see cref="EngineComposer"/> builds it.
///
/// <para>
/// <see cref="Close"/> is the law of К-L20, quiesce, fence, teardown, with the step order of
/// RESOURCE_OWNERSHIP_AND_LIFETIME section 4.1 (the eight steps). No native state is dismantled
/// while the simulation thread may still run: a missed fence ends the process instead, because a
/// leak on exit is harmless and a use after free is not.
/// </para>
/// </summary>
internal sealed class EngineSession : IDisposable
{
    /// <summary>The time the whole fence may take: the join of the thread and the wait for the pipeline.</summary>
    public static readonly TimeSpan DefaultFenceDeadline = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan QuiescencePollInterval = TimeSpan.FromMilliseconds(10);

    private readonly NativeWorld _world;
    private readonly ManagedBusBridge _busBridge;
    private readonly ModIntegrationPipeline _pipeline;
    private readonly GameServices _services;
    private readonly GameLoop _loop;
    private readonly ModMenuController _controller;
    private readonly ParallelSystemScheduler _scheduler;
    private readonly ModFaultHandler _faultHandler;
    private readonly ShutdownTransactionHooks? _hooks;
    private readonly SimulationStateController _quiescence;
    private readonly EngineLog _log;

    private readonly object _healthLock = new();
    private readonly List<DegradedReason> _degradedReasons = new();

    private EngineProbe? _probe;
    private bool _isClosed;
    private SessionEnd _end = SessionEnd.Nothing;
    private ExceptionDispatchInfo? _whyItDidNotEnd;

    public EngineSession(
        NativeWorld world,
        ManagedBusBridge busBridge,
        ModIntegrationPipeline pipeline,
        GameServices services,
        GameLoop loop,
        ModMenuController controller,
        ParallelSystemScheduler scheduler,
        ModFaultHandler faultHandler,
        ShutdownTransactionHooks? hooks = null)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _busBridge = busBridge ?? throw new ArgumentNullException(nameof(busBridge));
        _pipeline = pipeline ?? throw new ArgumentNullException(nameof(pipeline));
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _loop = loop ?? throw new ArgumentNullException(nameof(loop));
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
        _faultHandler = faultHandler ?? throw new ArgumentNullException(nameof(faultHandler));
        _hooks = hooks;
        _log = hooks?.Log ?? EngineLog.Shared;
        _quiescence = new SimulationStateController(
            onPausedChanged: null,
            isPipelineQuiescentOverride: hooks?.PipelineQuiescentOverride);
    }

    /// <summary>The simulation loop. The host starts it; <see cref="Close"/> stops it.</summary>
    public GameLoop Loop => _loop;

    /// <summary>The editing session of the mod menu.</summary>
    public ModMenuController Controller => _controller;

    /// <summary>What the start did not stop for. The composer sets it once the mods are loaded.</summary>
    public StartReport Start { get; private set; } = StartReport.Empty;

    /// <summary>
    /// The faults of the loaded mods, then those with which mods were unloaded in this run of the game. Any
    /// thread may read them.
    /// </summary>
    public IReadOnlyList<ModFault> ReadFaults() => _faultHandler.ReadFaults();

    /// <summary>
    /// Grows when a mod faults for the first time or a fault ends. One read without an allocation, for a frame
    /// that asks whether <see cref="ReadFaults"/> has something new.
    /// </summary>
    public long FaultRevision => _faultHandler.Revision;

    /// <summary>
    /// The read-only view of this session for a development tool; the same one at every call. Until
    /// the first call nothing is kept for it. For the main thread, like the changes of the mod set.
    /// </summary>
    public EngineProbe OpenProbe() =>
        _probe ??= new EngineProbe(this, _world, _loop, _scheduler, _pipeline, _faultHandler);

    /// <summary>
    /// Tells the probe, if there is one, that the active mods may have changed. For the main thread,
    /// on which the mod set changes.
    /// </summary>
    internal void NoteModSetChanged() => _probe?.RefreshMods();

    /// <summary>
    /// Keeps what the start found, and writes it: nobody may be there to ask for it.
    /// </summary>
    internal void NoteStart(StartReport report)
    {
        Start = report;
        foreach (ValidationWarning warning in report.Warnings)
            _log.Write(EngineLogLevel.Warning, warning.ModId, warning.Message, mark: $"[START][WARNING][{warning.ModId}]");
        foreach (ModDiscoveryProblem problem in report.Problems)
            _log.Write(EngineLogLevel.Warning, "mods", problem.Message, mark: "[START][WARNING][mods]");
        foreach (ModLeftOut mod in report.LeftOut)
        {
            _log.Write(
                EngineLogLevel.Warning, mod.ModId, $"The scene starts without it ({mod.Kind}): {mod.Reason}",
                mark: $"[START][WARNING][{mod.ModId}]");
        }
    }

    /// <summary>
    /// Raised when a Degraded reason comes or goes, on the thread that caused it. For a faulting mod
    /// that is a simulation thread, so a handler must be thread-safe and short.
    /// </summary>
    public event Action<EngineHealthChanged>? HealthChanged;

    /// <summary>
    /// The current health (ENGINE_LIFECYCLE_AND_TRANSACTIONS section 4.1, making Degraded real).
    /// Any thread may read it.
    /// </summary>
    public EngineHealth Health
    {
        get
        {
            lock (_healthLock)
            {
                if (_degradedReasons.Count == 0)
                    return EngineHealth.Normal;
                return new EngineHealth(EngineHealthKind.Degraded, _degradedReasons.ToArray());
            }
        }
    }

    /// <summary>
    /// Records a reason. A mod has one at a time: a second one for the same mod is ignored. Any
    /// thread may call it.
    /// </summary>
    public void ReportDegraded(DegradedReason reason)
    {
        if (reason is null)
            throw new ArgumentNullException(nameof(reason));

        bool entered;
        lock (_healthLock)
        {
            if (reason.ModId is not null)
            {
                foreach (DegradedReason existing in _degradedReasons)
                {
                    if (string.Equals(existing.ModId, reason.ModId, StringComparison.Ordinal))
                        return;
                }
            }
            entered = _degradedReasons.Count == 0;
            _degradedReasons.Add(reason);
        }
        HealthChanged?.Invoke(new EngineHealthChanged(entered, reason, EngineHealthKind.Degraded));
    }

    /// <summary>
    /// Removes the reason of a mod. The pipeline calls it when the mod is unloaded, which is what
    /// the advice of the reason asks for. A mod without a reason is not an error.
    /// </summary>
    public void ClearDegradedForMod(string modId)
    {
        if (modId is null)
            return;

        DegradedReason? removed = null;
        bool exited = false;
        lock (_healthLock)
        {
            for (int i = _degradedReasons.Count - 1; i >= 0; i--)
            {
                if (string.Equals(_degradedReasons[i].ModId, modId, StringComparison.Ordinal))
                {
                    removed = _degradedReasons[i];
                    _degradedReasons.RemoveAt(i);
                }
            }
            exited = removed is not null && _degradedReasons.Count == 0;
        }
        if (removed is not null)
        {
            HealthChanged?.Invoke(new EngineHealthChanged(
                Entered: false,
                removed,
                exited ? EngineHealthKind.Normal : EngineHealthKind.Degraded));
        }
    }

    /// <summary>
    /// Runs the shutdown transaction and says what it dropped and what warned. The same goes to the log, with
    /// one closing line that is written only when every step has run. A second call does nothing and gives the
    /// answer of the first; when a step threw, the later ones have not run, and it throws the same again. The thread
    /// that owns the session calls it, and that need not be the one that made it.
    /// </summary>
    public SessionEnd Close()
    {
        if (_isClosed)
        {
            _whyItDidNotEnd?.Throw();
            return _end;
        }
        _isClosed = true;

        try
        {
            return RunTheShutdown();
        }
        catch (Exception ex)
        {
            _whyItDidNotEnd = ExceptionDispatchInfo.Capture(ex);
            throw;
        }
    }

    private SessionEnd RunTheShutdown()
    {
        // S1 and S2: stop the intake, then the fence. Its two waits share one deadline, so the
        // second gets what the first left.
        TimeSpan deadline = _hooks?.FenceDeadline ?? DefaultFenceDeadline;
        Func<TimeSpan, bool> fence = _hooks?.SimFenceOverride ?? _loop.TryStop;
        TimeProvider clock = _hooks?.Clock ?? TimeProvider.System;
        long fenceStart = clock.GetTimestamp();

        bool threadStopped = fence(deadline);
        bool quiescent = threadStopped && WaitPipelineQuiescent(clock, fenceStart, deadline);
        if (!threadStopped || !quiescent)
        {
            Abort(new ShutdownAbortReport(threadStopped, quiescent, deadline));
            return _end;
        }
        Step(ShutdownStep.FencePassed);

        // S3: no handler may run any more, so what is queued is dropped and not delivered.
        int droppedEvents = _services.DropDeferred();
        Step(ShutdownStep.DeferredDropped);

        // Behind the fence that is true, and the native part of an unload refuses without it. Other code of the
        // process can have left the flag in any state.
        ModUnloadInterop.SetSimPaused(true);

        // S4. A commit of the mod menu can be half done, because the window can close between two of its
        // steps. What it had begun to load is no active mod yet, so it has to leave first.
        var warnings = new List<ValidationWarning>(_controller.Abandon());

        // The pipeline refuses to unload while its running flag is set, and the mod menu sets
        // that flag whenever it closes. Behind the fence nothing runs, whatever the flag says.
        _pipeline.Pause();
        int unloadedMods = _pipeline.GetActiveMods().Count;
        warnings.AddRange(_pipeline.UnloadAll());
        Step(ShutdownStep.ModsUnloaded);

        // Behind the regular mods, whose types are built on those of the shared ones.
        _pipeline.ReleaseShared(warnings);

        // Behind the shared ones, because a static field of theirs can hold a mod, and that is no leak.
        _pipeline.NameThoseStillInMemory(warnings);
        foreach (ValidationWarning warning in warnings)
            WriteLog(EngineLogLevel.Warning, $"[SHUTDOWN][WARNING][{warning.ModId}]", warning.Message);
        _end = new SessionEnd(droppedEvents, unloadedMods, warnings, ModsThatKeptTheirMemory(warnings));
        Step(ShutdownStep.SharedModsReleased);

        // S5.
        SystemGraphInterop.Clear();
        WakeRegistryInterop.Clear();
        SchedulerAdapter.ClearCallback();
        Step(ShutdownStep.NativeSchedulerCleared);

        _busBridge.Shutdown();
        Step(ShutdownStep.NativeBusCleared);

        // S7. The world refuses while a span or a batch is live. After a passed fence that is a
        // broken invariant and not something to wait for, so there is no retry
        // (RESOURCE_OWNERSHIP_AND_LIFETIME section 6.2, refuse, then fail fast).
        WorldTeardownResult teardown =
            _hooks?.WorldTeardownOverride?.Invoke() ?? _world.DisposeChecked();
        if (!teardown.Destroyed)
        {
            Abort(ShutdownAbortReport.ForBusyWorld(
                teardown.ActiveSpans, teardown.ActiveBatches, deadline));
            return _end;
        }
        Step(ShutdownStep.WorldDisposed);

        WriteLog(
            EngineLogLevel.Info, "[SHUTDOWN]",
            $"session closed: {droppedEvents} deferred event(s) dropped, " +
            $"{unloadedMods} mod(s) unloaded, {warnings.Count} warning(s).");
        return _end;
    }

    /// <summary><see cref="Close"/> for a caller that does not ask what was dropped.</summary>
    public void Dispose() => Close();

    private static List<string> ModsThatKeptTheirMemory(IReadOnlyList<ValidationWarning> warnings)
    {
        var modIds = new List<string>();
        foreach (ValidationWarning warning in warnings)
        {
            if (warning.Kind == ValidationWarningKind.MemoryNotReleased && !modIds.Contains(warning.ModId))
                modIds.Add(warning.ModId);
        }
        return modIds;
    }

    /// <summary>
    /// Polls until the compute pipeline is quiescent (К-L18) or the deadline of the fence, counted
    /// from <paramref name="fenceStart"/>, has passed. It asks at least once.
    /// </summary>
    private bool WaitPipelineQuiescent(TimeProvider clock, long fenceStart, TimeSpan deadline)
    {
        while (true)
        {
            if (_quiescence.IsPipelineQuiescent())
                return true;
            if (clock.GetElapsedTime(fenceStart) >= deadline)
                return false;
            Thread.Sleep(QuiescencePollInterval);
        }
    }

    private void Abort(ShutdownAbortReport report)
    {
        Step(ShutdownStep.Aborted);
        if (_hooks?.OnAbort is { } onAbort)
        {
            onAbort(report);
            return;
        }

        // It writes the message to standard error and ends the process without another step.
        _log.FlushBeforeTheEnd();
        Environment.FailFast(report.Describe());
    }

    /// <summary>Writes one line and lets it get out, because each next step can end the process.</summary>
    private void WriteLog(EngineLogLevel level, string mark, string text)
    {
        _log.Write(level, "shutdown", text, mark);
        _log.Flush();
    }

    private void Step(ShutdownStep step) => _hooks?.OnStep?.Invoke(step);
}
