using DualFrontier.Contracts.Modding;

namespace DualFrontier.Application.Modding;

/// <summary>A mod that a <see cref="IModDiscoverer"/> found, not loaded yet.</summary>
/// <param name="Path">What <see cref="ModIntegrationPipeline.Apply"/> takes to load it.</param>
/// <param name="Manifest">Its manifest.</param>
public sealed record DiscoveredModInfo(string Path, ModManifest Manifest);
