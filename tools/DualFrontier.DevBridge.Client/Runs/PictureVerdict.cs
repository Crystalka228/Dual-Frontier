using DualFrontier.DevBridge.Client.Verdicts;

namespace DualFrontier.DevBridge.Client.Runs;

/// <summary>Whether two pictures match, and what that means for the run.</summary>
public sealed record PictureVerdict(bool Same, RunVerdict Verdict);
