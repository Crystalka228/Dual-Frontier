using DualFrontier.DevBridge.Client.Verdicts;

namespace DualFrontier.DevBridge.Client.Runs;

/// <summary>
/// An answer that is not a success: either <c>Refusal</c>, a sentence for a caller that used the engine
/// wrongly or at a bad moment, or <c>Verdict</c>, a failure of the run. One of the two is null.
/// </summary>
public sealed record CallProblem(string? Refusal, RunVerdict? Verdict);
