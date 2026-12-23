using System;

namespace DualFrontier.Contracts.Attributes;

/// <summary>
/// How often a system runs: once every N simulation ticks.
/// See <see cref="TickRates"/> for the canonical constants.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class TickRateAttribute : Attribute
{
    /// <summary>
    /// The ticks from one run of the system to the next.
    /// </summary>
    public int TicksPerUpdate { get; }

    /// <summary>
    /// Creates the attribute with the given rate (see <see cref="TickRates"/>).
    /// </summary>
    public TickRateAttribute(int ticksPerUpdate)
    {
        TicksPerUpdate = ticksPerUpdate;
    }
}

/// <summary>
/// Canonical tick-rate constants for <see cref="TickRateAttribute"/>.
/// Defined here so the attribute can be applied from anywhere without taking
/// a dependency on <c>DualFrontier.Core.Scheduling</c>. The constants are
/// duplicated in <c>DualFrontier.Core.Scheduling.TickRates</c> — values must
/// match. Seconds are at 30 ticks per second.
/// </summary>
public static class TickRates
{
    /// <summary>Every tick — projectile physics, UI responsiveness.</summary>
    public const int REALTIME = 1;

    /// <summary>Every 3 ticks — combat, responsive systems.</summary>
    public const int FAST = 3;

    /// <summary>Every 15 ticks — normal logic: jobs, skills, mana.</summary>
    public const int NORMAL = 15;

    /// <summary>Every 60 ticks (about 2 s) — needs, mood, ether growth.</summary>
    public const int SLOW = 60;

    /// <summary>Every 3600 ticks (about 2 min) — social, raids, trade.</summary>
    public const int RARE = 3600;
}
