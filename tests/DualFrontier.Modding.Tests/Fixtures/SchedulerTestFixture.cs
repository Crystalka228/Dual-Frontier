using System.Collections.Generic;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Scheduling;

namespace DualFrontier.Modding.Tests.Fixtures;

/// <summary>
/// A scheduler without mods and without buses, for a test of the scheduler or the loop alone. A test that
/// loads a mod takes <see cref="Pipeline.ApplyHarness"/>. The world belongs to the test, because the
/// scheduler uses it for as long as it runs.
/// </summary>
internal static class SchedulerTestFixture
{
    public static ParallelSystemScheduler BuildIsolated(
        IReadOnlyList<SystemPhase> phases,
        TickScheduler ticks,
        NativeWorld nativeWorld,
        IModFaultSink? faultSink = null,
        IReadOnlyDictionary<SystemBase, SystemMetadata>? systemMetadata = null)
    {
        return new ParallelSystemScheduler(
            phases,
            ticks,
            systemMetadata ?? new Dictionary<SystemBase, SystemMetadata>(),
            faultSink ?? new NullModFaultSink(),
            nativeWorld);
    }
}
