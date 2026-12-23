using System;
using System.Diagnostics;

namespace DualFrontier.Application.Loop
{
    /// <summary>
    /// Measures time that has passed: between two turns of a loop, or since a wait began. The clock of the
    /// system is no substitute, because a person or a time server can set it back or ahead meanwhile.
    /// </summary>
    public sealed class FrameClock
    {
        private readonly Stopwatch _sw = Stopwatch.StartNew();
        private long _lastTicks = 0;

        /// <summary>Elapsed time since FrameClock was created.</summary>
        public TimeSpan Now => _sw.Elapsed;

        /// <summary>
        /// Returns the seconds since the last call, or since the creation at the first one.
        /// Call once per loop iteration.
        /// </summary>
        public float Update()
        {
            long current = _sw.ElapsedTicks;
            float delta = (float)(current - _lastTicks)
                          / Stopwatch.Frequency;
            _lastTicks = current;
            return delta;
        }
    }
}