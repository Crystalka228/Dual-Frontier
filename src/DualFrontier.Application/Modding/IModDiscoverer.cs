namespace DualFrontier.Application.Modding;

/// <summary>
/// Finds the mods that could be loaded. It only lists them: which of them fit together is decided by
/// <see cref="ModIntegrationPipeline.Apply"/>.
/// </summary>
public interface IModDiscoverer
{
    /// <summary>
    /// The mods in no particular order, and what was found that cannot be offered. The path of a mod is
    /// what <see cref="ModIntegrationPipeline.Apply"/> takes. It throws when the place itself cannot be
    /// read.
    /// </summary>
    ModDiscovery Discover();
}
