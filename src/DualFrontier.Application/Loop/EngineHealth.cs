using System;
using System.Collections.Generic;

namespace DualFrontier.Application.Loop;

/// <summary>Who caused a Degraded reason.</summary>
internal enum DegradedSource
{
    Mod,
    Core,
}

/// <summary>
/// One reason why the session is degraded (ENGINE_LIFECYCLE_AND_TRANSACTIONS section 4.1, making
/// Degraded real). Doing what <paramref name="Advice"/> says must end the reason.
/// </summary>
/// <param name="Source">Who caused it.</param>
/// <param name="FaultClass">What happened, in a few words.</param>
/// <param name="TickId">The tick on which it happened.</param>
/// <param name="Advice">What the player can do about it.</param>
/// <param name="ModId">The mod at fault, by which the reason is found again; null for a core reason.</param>
internal sealed record DegradedReason(
    DegradedSource Source,
    string FaultClass,
    long TickId,
    string Advice,
    string? ModId = null)
{
    /// <summary>The reason of a mod whose systems are skipped since <paramref name="tickId"/>.</summary>
    public static DegradedReason ForQuarantinedMod(string modId, long tickId) =>
        new(
            DegradedSource.Mod,
            FaultClass: "mod fault (quarantined)",
            TickId: tickId,
            Advice: $"reload or remove mod '{modId}'",
            ModId: modId);

    /// <summary>
    /// The reason of a mod whose fault a host reported on <paramref name="tickId"/>. Its systems still run.
    /// </summary>
    public static DegradedReason ForReportedMod(string modId, long tickId) =>
        ForQuarantinedMod(modId, tickId) with { FaultClass = "mod fault (reported)" };
}

/// <summary>Whether the session has a Degraded reason. It is an annotation and not a session state.</summary>
internal enum EngineHealthKind
{
    Normal,
    Degraded,
}

/// <summary>A snapshot of the health of a session, from <see cref="EngineSession.Health"/>.</summary>
internal sealed record EngineHealth(EngineHealthKind Kind, IReadOnlyList<DegradedReason> Reasons)
{
    /// <summary>Health without a reason.</summary>
    public static readonly EngineHealth Normal =
        new(EngineHealthKind.Normal, Array.Empty<DegradedReason>());
}

/// <summary>A reason came or went.</summary>
/// <param name="Entered">
/// True when <paramref name="Reason"/> is the first one, so the session has just become degraded.
/// </param>
/// <param name="Reason">The reason that came or went.</param>
/// <param name="ResultingKind">The health after the change.</param>
internal sealed record EngineHealthChanged(bool Entered, DegradedReason Reason, EngineHealthKind ResultingKind);
