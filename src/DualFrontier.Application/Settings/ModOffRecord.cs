namespace DualFrontier.Application.Settings;

/// <summary>
/// Why a mod that the player had switched on does not start with the next scene. The settings keep it until he switches
/// the mod on again.
/// </summary>
/// <param name="Kind">"refused" when a scene could not take the mod in, "fault" when it broke while it ran.</param>
/// <param name="Reason">What was said against it, or what it threw.</param>
/// <param name="Version">The version of the mod at that time, so that another one can be told from it.</param>
/// <param name="Tick">The tick of the fault; 0 for one that was refused.</param>
/// <param name="At">When it happened, in UTC as ISO 8601.</param>
internal sealed record ModOffRecord(string Kind, string Reason, string Version, long Tick, string At);
