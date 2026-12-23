using DualFrontier.Contracts.Distribution;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// What a test wires differently from <see cref="ApplyHarness"/>'s default. Everything that is not
/// here is as the composition root has it, so a departure from production always carries a name and a
/// reason.
/// </summary>
internal sealed record ApplyHarnessOptions
{
    /// <summary>
    /// The scenario of the distribution, and with it the seed of the world. Production always has one;
    /// a mod that does not read it loads without.
    /// </summary>
    internal ScenarioConfig? Scenario { get; init; }

    /// <summary>
    /// The contract store throws when the contracts of a mod are revoked. No store of the engine does.
    /// It is the only collaborator of the unload chain behind an interface, so it is the only step a
    /// test can break to see that the later ones still run.
    /// </summary>
    internal bool RevokingContractsFails { get; init; }
}
