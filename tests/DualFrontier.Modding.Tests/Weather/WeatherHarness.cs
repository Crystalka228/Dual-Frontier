using System;
using DualFrontier.Application.Modding;
using DualFrontier.Core.Bus;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Modding;
using DualFrontier.Core.Scheduling;
using DualFrontier.Modding.Tests.Fixtures;
using DualFrontier.Modding.Tests.Pipeline;
using DualFrontier.Modding.Tests.Sharing;

namespace DualFrontier.Modding.Tests.Weather;

/// <summary>
/// The two weather mods, loaded from their deployed output through a whole pipeline. Only the
/// presentation sink is a double.
/// </summary>
internal sealed class WeatherHarness : IDisposable
{
    internal static string ContractsPath => TestModPaths.Of("dualfrontier.weather.contracts");
    internal static string WeatherPath => TestModPaths.Of("DualFrontier.Mod.Weather");
    internal static string GateNegativePath => TestModPaths.Of("tests.weather.gate.negative");

    private readonly ApplyHarness _engine = new();

    internal NativeWorld World => _engine.World;
    internal ModRegistry Registry => _engine.Registry;
    internal TickScheduler Ticks => _engine.Ticks;
    internal ParallelSystemScheduler Scheduler => _engine.Scheduler;
    internal ModIntegrationPipeline Pipeline => _engine.Pipeline;
    internal GameServices Services => _engine.Services;
    internal RecordingPresentationSink Sink => _engine.Sink;

    internal PipelineResult ApplyWeatherPair() => _engine.Apply(ContractsPath, WeatherPath);

    internal void Tick(int count)
    {
        for (int i = 0; i < count; i++)
            _engine.Tick();
    }

    internal KernelCapabilityRegistry Ledger => Pipeline.GetKernelCapabilitiesForTests();

    public void Dispose() => _engine.Dispose();

    internal static string Describe(PipelineResult r) => ApplyHarness.Describe(r);
}
