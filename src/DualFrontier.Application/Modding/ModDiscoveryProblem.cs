using System;
using System.Collections.Generic;

namespace DualFrontier.Application.Modding;

/// <summary>Why one or more mod directories are not offered.</summary>
/// <param name="Paths">The directories.</param>
/// <param name="RepeatedId">
/// The id that all of them declare; null when the problem is a manifest that cannot be read, because then
/// no id is known.
/// </param>
/// <param name="Message">The problem in one sentence, with the directories.</param>
public sealed record ModDiscoveryProblem(IReadOnlyList<string> Paths, string? RepeatedId, string Message)
{
    /// <summary>What the reader of the manifest said; null when the problem is a repeated id.</summary>
    public string? Reason { get; init; }

    internal static ModDiscoveryProblem OfRepeatedId(string id, IReadOnlyList<string> paths)
        => new(paths, id,
            $"The mod '{id}' is there {paths.Count} times, in '{string.Join("' and in '", paths)}'. " +
            "None of them can be loaded; remove those that do not belong.");

    internal static ModDiscoveryProblem OfUnreadableManifest(string path, string reason)
        => new(new[] { path }, RepeatedId: null, $"The manifest in '{path}' cannot be read: {reason}")
        {
            Reason = reason,
        };
}
