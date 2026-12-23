using System;
using System.Collections.Generic;
using DualFrontier.Application.Modding;

namespace DualFrontier.Application.Loop;

/// <summary>What the start of the session did not stop for, kept for whoever shows it afterwards.</summary>
/// <param name="Warnings">What the pipeline warned about while it loaded the root mods.</param>
/// <param name="Problems">
/// The directories of the mods folder that hold no mod the game could load, such as a manifest that cannot be
/// read.
/// </param>
internal sealed record StartReport(
    IReadOnlyList<ValidationWarning> Warnings, IReadOnlyList<ModDiscoveryProblem> Problems)
{
    /// <summary>A start with nothing to say.</summary>
    public static readonly StartReport Empty =
        new(Array.Empty<ValidationWarning>(), Array.Empty<ModDiscoveryProblem>());
}
