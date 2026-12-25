using System;
using System.Collections.Generic;
using DualFrontier.Application.Modding;

namespace DualFrontier.Application.Loop;

/// <summary>What the start of the session did not stop for, kept for whoever shows it afterwards.</summary>
/// <param name="Warnings">
/// What the pipeline warned about while it loaded the mods. Of a try that was given up only what may have stayed behind
/// is in it.
/// </param>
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

    /// <summary>
    /// The mods that the scene was to have and runs without, by their ids: those the player had switched on, and those
    /// that only came along and were refused.
    /// </summary>
    public IReadOnlyList<ModLeftOut> LeftOut { get; init; } = Array.Empty<ModLeftOut>();

    /// <summary>The ids of the mods that run only because one that the player switched on needs them.</summary>
    public IReadOnlyList<string> CameAlong { get; init; } = Array.Empty<string>();
}
