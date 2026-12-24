using System;
using System.Reflection;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Sdk;
using DualFrontier.Core.ECS;

namespace DualFrontier.Application.Modding;

/// <summary>
/// Runs an <see cref="ISimulationSystem"/> as a <see cref="SystemBase"/>, so that the scheduler, the graph and
/// the containment of faults know one kind of system. It is generic because the graph tells systems apart by
/// their type. The declarations are those of the wrapped system.
/// </summary>
/// <typeparam name="TSystem">The wrapped system.</typeparam>
// Analyzer rule DFK013 asks for this attribute and cannot see TickRateDeclaration, which gives the rate that
// counts.
[TickRate(TickRates.REALTIME)]
internal sealed class SystemAdapter<TSystem> : SystemBase where TSystem : class, ISimulationSystem
{
    private static readonly SystemAccessAttribute? CachedAccess =
        typeof(TSystem).GetCustomAttribute<SystemAccessAttribute>(inherit: false);

    private static readonly TickRateAttribute? CachedTickRate =
        typeof(TSystem).GetCustomAttribute<TickRateAttribute>(inherit: false);

    private readonly TSystem _system;
    private readonly SystemContextView _view;

    // Public, because ModRegistry constructs it by reflection.
    public SystemAdapter(TSystem system, ModRegistry registry, ModSubScheduler unit, Func<long> tickSource)
    {
        _system = system ?? throw new ArgumentNullException(nameof(system));
        _view = new SystemContextView(registry, unit, tickSource, typeof(TSystem));
    }

    internal override SystemAccessAttribute? AccessDeclaration => CachedAccess;

    internal override TickRateAttribute? TickRateDeclaration => CachedTickRate;

    internal override string ReportedName => typeof(TSystem).FullName ?? typeof(TSystem).Name;

    protected override void OnInitialize() => _system.Initialize(_view);

    public override void Update(float delta) => _system.Tick(_view);

    protected override void OnDispose() => _system.OnDispose();
}
