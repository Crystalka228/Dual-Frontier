using System.Collections.Generic;

namespace DualFrontier.Launcher.ModMenu;

/// <summary>A part of the details that stands out: a fault, a refusal, a reason.</summary>
/// <param name="Tone">What it means.</param>
/// <param name="Title">What it is about.</param>
/// <param name="Sentences">What the engine says to it, each a paragraph.</param>
/// <param name="Verbatim">What somebody else says, such as an exception, in his own words; null when nobody does.</param>
/// <param name="VerbatimKind">The kind of the exception; null when there is none.</param>
internal sealed record DetailsBox(
    Tone Tone, string Title, IReadOnlyList<string> Sentences, string? Verbatim = null, string? VerbatimKind = null);

/// <summary>One fact about a mod.</summary>
internal readonly record struct DetailsFact(string Label, string Value);

/// <summary>What stands beside the list about the selected row, the weightiest first.</summary>
internal sealed record MenuDetails(
    string Name, string Id, IReadOnlyList<DetailsBox> Boxes, IReadOnlyList<DetailsFact> Facts);
