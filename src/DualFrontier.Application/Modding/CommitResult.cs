using System;
using System.Collections.Generic;

namespace DualFrontier.Application.Modding;

/// <summary>
/// Outcome of a commit of the mod menu (MOD_OS_ARCHITECTURE section 9.2, hot reload through the menu). After a
/// success the simulation goes on. After a failure the session stays open and the simulation paused. A failure that
/// the manifests show comes before anything is unloaded; after a later one, what was unloaded stays unloaded.
/// </summary>
/// <param name="Success">
/// Whether every mod that was put in is active. A warning does not make a failure, and a commit that puts
/// nothing in succeeds.
/// </param>
/// <param name="Errors">
/// Why the mods that were put in were refused, each by the id of its mod; empty on success.
/// </param>
/// <param name="Warnings">What went wrong without stopping the commit.</param>
/// <param name="NewlyActiveModIds">
/// The regular mods that are active now and were not before. Empty on a failure.
/// </param>
/// <param name="NewlyInactiveModIds">
/// The mods that were active and are not any more, in the order in which they left; after a failure, what it had
/// already unloaded. A reloaded one is here only when it did not come back.
/// </param>
public sealed record CommitResult(
    bool Success,
    IReadOnlyList<ValidationError> Errors,
    IReadOnlyList<ValidationWarning> Warnings,
    IReadOnlyList<string> NewlyActiveModIds,
    IReadOnlyList<string> NewlyInactiveModIds)
{
    /// <summary>
    /// The mods that were unloaded because they were at fault, whether the player had touched them or not.
    /// </summary>
    public IReadOnlyList<string> UnloadedAtFault { get; init; } = Array.Empty<string>();

    /// <summary>The mods that were unloaded and loaded anew.</summary>
    public IReadOnlyList<string> ReloadedModIds { get; init; } = Array.Empty<string>();
}
