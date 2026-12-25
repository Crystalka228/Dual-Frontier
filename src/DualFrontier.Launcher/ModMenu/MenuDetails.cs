using System.Collections.Generic;

namespace DualFrontier.Launcher.ModMenu;

/// <summary>What a part of the details is worth when there is no room for all of them.</summary>
internal enum DetailsWeight
{
    /// <summary>What has happened to the mod: a fault, a refusal.</summary>
    News,

    /// <summary>
    /// Why the mod cannot be switched, or why there is none. The list points here for the reason, so it is never missing.
    /// </summary>
    Reasons,

    /// <summary>What is good to know. It goes before a reason does.</summary>
    Remarks,
}

/// <summary>A part of the details that stands out: a fault, a refusal, a reason.</summary>
/// <param name="Tone">What it means.</param>
/// <param name="Title">What it is about.</param>
/// <param name="Sentences">What the engine says to it, each a paragraph, the weightiest first.</param>
/// <param name="Verbatim">What somebody else says, such as an exception, in his own words; null when nobody does.</param>
/// <param name="VerbatimKind">The kind of the exception; null when there is none.</param>
internal sealed record DetailsBox(
    Tone Tone, string Title, IReadOnlyList<string> Sentences, string? Verbatim = null, string? VerbatimKind = null)
{
    public DetailsWeight Weight { get; init; }

    /// <summary>
    /// What stands in place of the last sentences when they have no room: the text at n - 1 for n of them. It is made
    /// here because a drawing makes no texts.
    /// </summary>
    public IReadOnlyList<string> More { get; init; } = [];
}

/// <summary>One fact about a mod.</summary>
internal readonly record struct DetailsFact(string Label, string Value);

/// <summary>What stands beside the list about the selected row, the weightiest first.</summary>
internal sealed record MenuDetails(
    string Name, string Id, IReadOnlyList<DetailsBox> Boxes, IReadOnlyList<DetailsFact> Facts)
{
    /// <summary>What the mod says about itself, under its id; empty when it says nothing.</summary>
    public string Description { get; init; } = "";

    /// <summary>Whether the button of a restart stands at the foot, so that the text ends above it.</summary>
    public bool HasRestart { get; init; }
}
