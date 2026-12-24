using System;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Sdk;

namespace Fixture.FaultyMod;

/// <summary>Throws in every tick it is given.</summary>
[SystemAccess(reads: new Type[0], writes: new Type[0])]
[TickRate(TickRates.REALTIME)]
public sealed class PumpSystem : ISimulationSystem
{
    /// <inheritdoc />
    public void Initialize(ISystemContext context)
    {
    }

    /// <inheritdoc />
    public void Tick(ISystemContext context) => throw new InvalidOperationException("the pump has no water");

    /// <inheritdoc />
    public void OnDispose()
    {
    }
}
