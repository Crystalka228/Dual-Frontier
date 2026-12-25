using System;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Threading;
using DualFrontier.Core.Scheduling;
using DualFrontier.Application.Bridge;
using DualFrontier.Application.Bridge.Commands;
using DualFrontier.Application.Bus;

namespace DualFrontier.Application.Loop
{
    /// <summary>
    /// Runs the scheduler at a fixed step on a thread of its own, independent of the frame rate. A
    /// loop that falls behind catches up, by at most five steps at a time, and drops the rest. The
    /// presentation tier learns of a tick only through the <see cref="PresentationBridge"/>.
    ///
    /// <para>
    /// The time a tick leaves over goes to the Background tier of the native bus (К-L15). A loop
    /// without a bus bridge skips that.
    /// </para>
    ///
    /// <para>
    /// Between two ticks the loop does what other threads asked of it: it runs the work of
    /// <see cref="Post"/>, and it stands still while <see cref="PauseOwners"/> names an owner. Work
    /// runs while paused as well.
    /// </para>
    /// </summary>
    internal sealed class GameLoop : IDisposable
    {
        public const float TargetTps = 30f;
        private const float FixedDelta = 1f / TargetTps;
        private const float MaxAccumulator = FixedDelta * 5f;
        private const long FixedDeltaMicros   = (long)(FixedDelta * 1_000_000f);
        // The part of a step that the Background drain leaves free, so that it does not delay the
        // next tick.
        private const long IdleSafetyMargin   = FixedDeltaMicros / 10;

        // After this much work the loop goes on, so that a sender that never stops cannot keep the
        // simulation from ticking. A work item that has begun is not cut short.
        private static readonly TimeSpan WorkBudget = TimeSpan.FromSeconds(FixedDelta / 3f);

        private readonly ParallelSystemScheduler _scheduler;
        private readonly TickScheduler _ticks;
        private readonly PresentationBridge _bridge;
        private readonly ManagedBusBridge? _busBridge;
        private readonly CancellationTokenSource _cts = new();
        private readonly SimulationRequests _requests = new();
        private Thread? _thread;
        private volatile float _speedMultiplier = 1f;

        // Belongs to the simulation thread; null until it runs.
        private FrameClock? _clock;

        // The thread that runs a work item, while it does; 0 otherwise. Another thread can never
        // read its own id here, so the comparison in RequireTurn needs no lock.
        private int _turnThread;

        // A tick that threw inside a work item.
        private ExceptionDispatchInfo? _tickFailure;

        public GameLoop(ParallelSystemScheduler scheduler,
                        TickScheduler ticks,
                        PresentationBridge bridge,
                        ManagedBusBridge? busBridge = null)
        {
            _scheduler = scheduler
                ?? throw new ArgumentNullException(nameof(scheduler));
            _ticks = ticks
                ?? throw new ArgumentNullException(nameof(ticks));
            _bridge = bridge
                ?? throw new ArgumentNullException(nameof(bridge));
            _busBridge = busBridge;
        }

        /// <summary>Starts the simulation thread.</summary>
        public void Start()
        {
            _thread = new Thread(RunLoop)
            {
                Name = "SimulationLoop",
                IsBackground = true
            };
            _thread.Start();
        }

        /// <summary>
        /// Whether <see cref="Start"/> was called. Before that no tick can run, and posted work waits. It is
        /// for the thread that starts the loop.
        /// </summary>
        public bool HasStarted => _thread is not null;

        /// <summary>
        /// Refuses the work that waits, cancels the loop and waits for its thread. The loop ends
        /// after the tick or the work item in progress, even when it is catching up. False means that
        /// the thread still runs: the caller must not dismantle anything the simulation can reach
        /// (CONCURRENCY_AND_MEMORY_MODEL section 6.2, quiesce, fence, teardown). A loop that was never
        /// started counts as stopped.
        /// </summary>
        public bool TryStop(TimeSpan deadline)
        {
            _requests.Close();
            _cts.Cancel();
            Thread? thread = _thread;
            return thread is null || thread.Join(deadline);
        }

        /// <summary>
        /// <see cref="TryStop"/> with a short wait whose result is lost. It is no fence, so the
        /// shutdown transaction does not use it.
        /// </summary>
        public void Stop() => _ = TryStop(TimeSpan.FromMilliseconds(2000));

        /// <summary>
        /// Takes or releases the hold of the engine on the pause. It returns at once: a tick or a work
        /// item in progress still runs to its end. Any thread may call it.
        /// </summary>
        public void SetPaused(bool paused) => SetHold(PauseOwners.Engine, paused);

        /// <summary>
        /// Takes or releases the hold of a window without the focus, like <see cref="SetPaused"/> in all else.
        /// </summary>
        public void SetPausedByFocus(bool paused) => SetHold(PauseOwners.Focus, paused);

        /// <summary>
        /// Takes or releases the hold of a screen that stands over the scene, like <see cref="SetPaused"/> in all else.
        /// </summary>
        public void SetPausedByScreen(bool paused) => SetHold(PauseOwners.Screen, paused);

        /// <summary>Who holds the pause. Any thread may read it.</summary>
        public PauseOwners PauseOwners => _requests.PauseOwners;

        /// <summary>Whether anybody holds the pause. Any thread may read it.</summary>
        public bool IsPaused => PauseOwners != PauseOwners.None;

        /// <summary>
        /// Ticks finished since the start. Any thread may read it; only on the simulation thread is it
        /// exact, elsewhere it can lag behind.
        /// </summary>
        public long Tick => _ticks.CurrentTick;

        /// <summary>Sets the speed; the value is clamped to 1 to 3.</summary>
        public void SetSpeed(float multiplier) =>
            _speedMultiplier = Math.Clamp(multiplier, 1f, 3f);

        /// <summary>
        /// Queues work that runs on the simulation thread between two ticks, in the order it was
        /// posted. Any thread may call it. A loop that has shut down gives back work that is already
        /// refused. Work posted before <see cref="Start"/> runs before the first tick.
        ///
        /// <para>
        /// The body may read the world and call the members that ask for a turn. It must release every
        /// span and batch before it returns, because the next tick follows.
        /// </para>
        /// </summary>
        public SimulationWork<T> Post<T>(Func<T> body)
        {
            var work = new SimulationWork<T>(body);
            _requests.Post(work);
            return work;
        }

        /// <summary>
        /// The time and the pause. It needs a turn: it is called from posted work, and throws elsewhere. So
        /// no tick is running when it answers.
        /// </summary>
        public SimulationState ReadState()
        {
            RequireTurn();
            return new SimulationState(_ticks.CurrentTick, _requests.PauseOwners);
        }

        /// <summary>
        /// Takes the hold of the bridge; harmless when it has it. When this returns no tick is
        /// running, and none starts but by <see cref="Step"/> until the hold is released.
        /// </summary>
        public SimulationState PauseForBridge()
        {
            RequireTurn();
            _requests.Hold(PauseOwners.Bridge);
            return ReadState();
        }

        /// <summary>
        /// Releases the hold of the bridge; harmless when it has none. The simulation runs on only
        /// when nobody else holds the pause.
        /// </summary>
        public SimulationState ResumeForBridge()
        {
            RequireTurn();

            // The time up to now was paused, or was spent in steps. Left on the clock it would come
            // back as a burst of ticks.
            if (_requests.Release(PauseOwners.Bridge))
                _clock?.Update();
            return ReadState();
        }

        /// <summary>
        /// Runs that many ticks back to back and stands still again. It is allowed only while the
        /// bridge holds the pause and the engine does not. It ends early between two ticks when the loop
        /// is cancelled or the engine takes the pause.
        /// </summary>
        public StepResult Step(int ticks)
        {
            RequireTurn();
            if (ticks < 1)
                throw new ArgumentOutOfRangeException(nameof(ticks), ticks, "A step runs at least one tick.");

            PauseOwners owners = _requests.PauseOwners;
            if ((owners & PauseOwners.Bridge) == 0)
                return new StepResult(StepStatus.NotPaused, TicksRun: 0, ReadState());
            if ((owners & PauseOwners.Engine) != 0)
                return new StepResult(StepStatus.HeldByEngine, TicksRun: 0, ReadState());

            int run = 0;
            while (run < ticks
                   && !_cts.IsCancellationRequested
                   && (_requests.PauseOwners & (PauseOwners.Bridge | PauseOwners.Engine)) == PauseOwners.Bridge)
            {
                RunTickInsideWork();
                run++;
            }
            return new StepResult(StepStatus.Stepped, run, ReadState());
        }

        /// <summary>
        /// Whether a tick threw in the work that runs now. The process ends as soon as that work returns,
        /// so its body must not tell anybody that the engine goes on. It needs a turn.
        /// </summary>
        public bool TickThrew
        {
            get
            {
                RequireTurn();
                return _tickFailure is not null;
            }
        }

        /// <summary>Throws unless the caller is a work item that the loop is running now.</summary>
        internal void RequireTurn()
        {
            if (Volatile.Read(ref _turnThread) != Environment.CurrentManagedThreadId)
                throw new InvalidOperationException(
                    "Only work posted to the simulation loop may do this, while it runs.");
        }

        private void SetHold(PauseOwners owner, bool held)
        {
            if (held)
                _requests.Hold(owner);
            else
                _requests.Release(owner);
        }

        private void RunLoop()
        {
            var clock = new FrameClock();
            _clock = clock;
            float accumulator = 0f;

            while (!_cts.Token.IsCancellationRequested)
            {
                if (MustStandStill())
                {
                    clock.Update();
                    Thread.Sleep(TimeSpan.FromMilliseconds(16));
                    continue;
                }

                float realDelta = clock.Update();
                accumulator += realDelta * _speedMultiplier;
                accumulator = Math.Min(accumulator, MaxAccumulator);

                while (accumulator >= FixedDelta && !_cts.IsCancellationRequested)
                {
                    RunTick();
                    accumulator -= FixedDelta;

                    if (MustStandStill())
                    {
                        // The whole steps still owed would run in a burst after the pause.
                        accumulator %= FixedDelta;
                        break;
                    }
                }

                float remaining = (FixedDelta - accumulator)
                                  / _speedMultiplier;
                int sleepMs = (int)(remaining * 1000f);
                if (sleepMs > 1)
                    Thread.Sleep(sleepMs);
            }
        }

        /// <summary>
        /// The gap between two ticks: runs the work that waits, then says whether the pause is held.
        /// When nobody asks anything it is one volatile read.
        /// </summary>
        private bool MustStandStill()
        {
            int signals = _requests.Signals;
            if (signals == 0)
                return false;

            if ((signals & SimulationRequests.WorkWaiting) != 0)
            {
                RunWork();
                signals = _requests.Signals;
            }
            return (signals & SimulationRequests.AnyPause) != 0;
        }

        private void RunWork()
        {
            long start = Stopwatch.GetTimestamp();
            while (_requests.TakeNext() is { } work)
            {
                Volatile.Write(ref _turnThread, Environment.CurrentManagedThreadId);
                try
                {
                    work.Run();
                }
                finally
                {
                    Volatile.Write(ref _turnThread, 0);
                }

                _tickFailure?.Throw();
                if (Stopwatch.GetElapsedTime(start) >= WorkBudget)
                    return;
            }
        }

        /// <summary>
        /// One tick: the phases, the word to the presentation tier, then the Background drain with
        /// the rest of the time.
        /// </summary>
        private void RunTick()
        {
            long tickStartTicks = Stopwatch.GetTimestamp();
            _scheduler.ExecuteTick(FixedDelta);
            _bridge.Enqueue(new TickAdvancedCommand((int)_ticks.CurrentTick));

            if (_busBridge is not null)
            {
                long elapsedMicros =
                    (Stopwatch.GetTimestamp() - tickStartTicks) * 1_000_000L
                    / Stopwatch.Frequency;
                long idleBudgetMicros = FixedDeltaMicros - elapsedMicros - IdleSafetyMargin;
                if (idleBudgetMicros > 0)
                    _busBridge.DrainBackgroundBatch((ulong)idleBudgetMicros);
            }
        }

        /// <summary>
        /// A tick that throws ends the process, because the state it leaves is undefined
        /// (CONCURRENCY_AND_MEMORY_MODEL section 7, fault policy). The work item hands every throw to
        /// its sender, so the loop keeps this one and throws it again.
        /// </summary>
        private void RunTickInsideWork()
        {
            try
            {
                RunTick();
            }
            catch (Exception ex)
            {
                _tickFailure = ExceptionDispatchInfo.Capture(ex);
                throw;
            }
        }

        public void Dispose() => Stop();
     }
}