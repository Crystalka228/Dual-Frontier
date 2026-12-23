using DualFrontier.DevBridge.Client.Verdicts;

namespace DualFrontier.DevBridge.Client.Runs;

/// <summary>Whether two pictures match, what that means for the run, and where the difference was drawn.</summary>
public sealed record PictureVerdict(bool Same, RunVerdict Verdict, string? DifferencePath);
