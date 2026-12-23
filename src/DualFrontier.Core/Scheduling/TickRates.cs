using System;

namespace DualFrontier.Core.Scheduling;

/// <summary>
/// The tick rates on the scheduler's side. The values must match
/// <c>DualFrontier.Contracts.Attributes.TickRates</c>, which systems declare
/// with. Seconds are at the 30 ticks per second of <c>GameLoop</c>.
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
