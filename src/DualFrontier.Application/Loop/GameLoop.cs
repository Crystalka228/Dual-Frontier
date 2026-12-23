using System;
using System.Diagnostics;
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

        private readonly ParallelSystemScheduler _scheduler;
        private readonly TickScheduler _ticks;
        private readonly PresentationBridge _bridge;
        private readonly ManagedBusBridge? _busBridge;
        private readonly CancellationTokenSource _cts = new();
        private Thread? _thread;
        private volatile float _speedMultiplier = 1f;
        private volatile bool _paused = false;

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
        /// Cancels the loop and waits for its thread. The loop ends after the tick in progress, even
        /// when it is catching up. False means that the thread still runs: the caller must not
        /// dismantle anything the simulation can reach (CONCURRENCY_AND_MEMORY_MODEL section 6.2,
        /// quiesce, fence, teardown). A loop that was never started counts as stopped.
        /// </summary>
        public bool TryStop(TimeSpan deadline)
        {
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
        /// Pauses or resumes. It returns at once: a tick in progress, and the catch-up it belongs to,
        /// still run.
        /// </summary>
        public void SetPaused(bool paused) => _paused = paused;

        /// <summary>What <see cref="SetPaused"/> was last told.</summary>
        public bool IsPaused => _paused;

        /// <summary>Sets the speed; the value is clamped to 1 to 3.</summary>
        public void SetSpeed(float multiplier) =>
            _speedMultiplier = Math.Clamp(multiplier, 1f, 3f);

        private void RunLoop()
        {
            var clock = new FrameClock();
            float accumulator = 0f;

            while (!_cts.Token.IsCancellationRequested)
            {
                float realDelta = clock.Update();

                if (_paused)
                {
                    Thread.Sleep(TimeSpan.FromMilliseconds(16));
                    continue;
                }

                accumulator += realDelta * _speedMultiplier;
                accumulator = Math.Min(accumulator, MaxAccumulator);

                while (accumulator >= FixedDelta && !_cts.IsCancellationRequested)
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

                    accumulator -= FixedDelta;
                }

                float remaining = (FixedDelta - accumulator)
                                  / _speedMultiplier;
                int sleepMs = (int)(remaining * 1000f);
                if (sleepMs > 1)
                    Thread.Sleep(sleepMs);
            }
        }

        public void Dispose() => Stop();
     }
}