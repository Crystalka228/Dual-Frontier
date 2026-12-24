using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using DualFrontier.Application.Modding;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// <see cref="ModFaultHandler"/>: the set of faulted mods, which any thread may report to, and the pipeline
/// that empties it at the next <see cref="ModIntegrationPipeline.Apply"/>.
/// </summary>
public sealed class ModFaultHandlerTests
{
    [Fact]
    public void ReportFault_AddsModToFaultedSet()
    {
        var handler = new ModFaultHandler();

        handler.ReportFault(Faults.Report("tests.fault.mod-a", "isolation violation"));

        IReadOnlyList<string> faulted = handler.GetFaultedMods();
        faulted.Should().ContainSingle().Which.Should().Be("tests.fault.mod-a");
    }

    [Fact]
    public void ReportFault_IsIdempotent()
    {
        // One tick can report several faults of a mod.
        var handler = new ModFaultHandler();

        handler.ReportFault(Faults.Report("tests.fault.mod-a", "first"));
        handler.ReportFault(Faults.Report("tests.fault.mod-a", "second"));

        IReadOnlyList<string> faulted = handler.GetFaultedMods();
        faulted.Should().ContainSingle().Which.Should().Be("tests.fault.mod-a");
    }

    [Fact]
    public void ReportFault_NullModId_NoThrow()
    {
        // A throw here would hide the fault that was being reported.
        var handler = new ModFaultHandler();

        Action act = () => handler.ReportFault(Faults.Report(null!, "anything"));

        act.Should().NotThrow();
        handler.GetFaultedMods().Should().BeEmpty();
    }

    [Fact]
    public void GetFaultedMods_EmptyByDefault()
    {
        var handler = new ModFaultHandler();

        IReadOnlyList<string> faulted = handler.GetFaultedMods();

        faulted.Should().BeEmpty();
    }

    [Fact]
    public void ClearFault_RemovesFromSet()
    {
        var handler = new ModFaultHandler();
        handler.ReportFault(Faults.Report("tests.fault.mod-a", "msg"));

        handler.ClearFault("tests.fault.mod-a");

        handler.GetFaultedMods().Should().BeEmpty();
    }

    [Fact]
    public void ClearFault_UnknownMod_NoThrow()
    {
        var handler = new ModFaultHandler();

        Action act = () => handler.ClearFault("tests.fault.never-faulted");

        act.Should().NotThrow();
    }

    [Fact]
    public void ConcurrentReportFault_ThreadSafe()
    {
        // Systems of one phase run on several threads.
        var handler = new ModFaultHandler();
        const int distinctMods = 64;
        const int duplicatesPerMod = 16;

        Parallel.For(0, distinctMods * duplicatesPerMod, i =>
        {
            int modIndex = i % distinctMods;
            handler.ReportFault(Faults.Report($"tests.fault.mod-{modIndex:D3}", $"hit {i}"));
        });

        IReadOnlyList<string> faulted = handler.GetFaultedMods();
        faulted.Should().HaveCount(distinctMods);
    }

    [Fact]
    public void ApplyAfterFault_DrainsFaultedMods()
    {
        using var h = new ApplyHarness();
        ModFaultHandler handler = h.Pipeline.GetFaultHandlerForTests();
        handler.ReportFault(Faults.Report("tests.fault.queued", "queued for drain"));
        handler.GetFaultedMods().Should().ContainSingle();

        PipelineResult result = h.Pipeline.Apply(Array.Empty<string>());

        result.Success.Should().BeTrue("empty mod batch is a valid Apply");
        handler.GetFaultedMods().Should().BeEmpty(
            "the drain at Apply step [-1] must clear every queued fault");
    }

    [Fact]
    public void ModLoader_HandleModFault_RoutesToHandler()
    {
        using var h = new ApplyHarness();
        ModFaultHandler handler = h.Pipeline.GetFaultHandlerForTests();

        var ex = new ModIsolationException("simulated isolation violation");
        Action act = () => h.Loader.HandleModFault("tests.fault.via-loader", ex);

        act.Should().NotThrow(
            "the loader hands the fault on and does not throw");
        handler.GetFaultedMods()
            .Should().ContainSingle()
            .Which.Should().Be("tests.fault.via-loader");
    }
}
