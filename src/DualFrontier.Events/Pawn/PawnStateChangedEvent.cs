using System.Collections.Generic;
using DualFrontier.Components.Pawn;
using DualFrontier.Contracts.Core;

namespace DualFrontier.Events.Pawn;

/// <summary>
/// A snapshot of one pawn for a HUD, published by <c>PawnStateReporterSystem</c>
/// on its SLOW tick. Nothing in the game subscribes to it yet. Need values are
/// wellness from 0 to 1, 1 best.
/// </summary>
public sealed record PawnStateChangedEvent : IEvent
{
    public required EntityId PawnId    { get; init; }
    public required string   Name      { get; init; }
    public required float    Satiety   { get; init; }
    public required float    Hydration { get; init; }
    public required float    Sleep     { get; init; }
    public required float    Comfort   { get; init; }
    public required float    Mood      { get; init; }
    public required string   JobLabel  { get; init; }
    public required bool     JobUrgent { get; init; }

    /// <summary>
    /// The three highest skills, highest level first and ties in
    /// <see cref="SkillKind"/> order. Empty when the pawn has no skills component
    /// or it was never populated.
    /// </summary>
    public required IReadOnlyList<(SkillKind Kind, int Level)> TopSkills { get; init; }
}
