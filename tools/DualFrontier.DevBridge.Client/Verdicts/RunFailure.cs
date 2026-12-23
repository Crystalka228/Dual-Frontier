namespace DualFrontier.DevBridge.Client.Verdicts;

/// <summary>One thing that went wrong, said so that a person who did not write the engine understands.</summary>
/// <param name="Code">One of <see cref="FailureCodes"/>.</param>
/// <param name="What">What happened.</param>
/// <param name="Where">What the run was doing then.</param>
/// <param name="Why">The cause as far as the tool can see it.</param>
public sealed record RunFailure(string Code, string What, string Where, string Why);
