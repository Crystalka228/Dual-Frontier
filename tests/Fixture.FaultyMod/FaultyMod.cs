using DualFrontier.Contracts.Modding;

namespace Fixture.FaultyMod;

/// <summary>A mod that loads and starts well, and whose one system throws as soon as the simulation runs.</summary>
public sealed class FaultyMod : IMod
{
    /// <inheritdoc />
    public void Initialize(IModApi api) => api.RegisterSystem<PumpSystem>();

    /// <inheritdoc />
    public void Unload()
    {
    }
}
