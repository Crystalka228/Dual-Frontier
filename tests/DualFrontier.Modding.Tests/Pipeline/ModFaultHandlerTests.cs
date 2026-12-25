using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Core.Diagnostics;
using DualFrontier.Core.ECS;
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

    // ---- Two loads of one mod ----

    [Fact]
    public void AQuestionById_GetsTheFaultOfTheNewestLoad_AndEachLoadIsCountedForItself()
    {
        var handler = new ModFaultHandler();
        handler.ReportFault(OfLoad(1, "earlier"));
        handler.ReportFault(OfLoad(2, "later"));
        handler.ReportFault(OfLoad(1, "earlier again"));
        handler.ReportFault(OfLoad(1, "and again"));

        ModFault newest = handler.GetFault(Mod)!;
        newest.First.Text.Should().Be("later");
        (newest.ModLoad, newest.Count).Should().Be((2, 1L));
        handler.GetLastFault(Mod).Should().Be(newest);
        handler.ReadFaults().Should().Equal(newest);
        handler.GetFaultedMods().Should().Equal(Mod);

        handler.EndFaultsOf(Mod, 2, keepRecord: false);
        handler.GetFault(Mod)!.Count.Should().Be(3);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheEndOfOneLoad_LeavesTheFaultOfTheOther_AndARecordOnlyWhenItIsWanted(bool keepRecord)
    {
        var handler = new ModFaultHandler();
        handler.ReportFault(OfLoad(1, "earlier"));
        handler.ReportFault(OfLoad(2, "later"));
        long revision = handler.Revision;

        handler.EndFaultsOf(Mod, 1, keepRecord);
        handler.HasFault(Mod).Should().BeTrue();
        handler.GetFault(Mod)!.ModLoad.Should().Be(2);
        handler.Revision.Should().BeGreaterThan(revision);

        handler.EndFaultsOf(Mod, 2, keepRecord);
        handler.HasFault(Mod).Should().BeFalse();
        handler.GetFaultedMods().Should().BeEmpty();
        handler.GetLastFault(Mod)?.First.Text.Should().Be("later");
        (handler.GetLastFault(Mod) is not null).Should().Be(keepRecord);
    }

    [Fact]
    public void ClearFault_EndsTheFaultsOfAllLoads_AndKeepsTheNewest()
    {
        var handler = new ModFaultHandler();
        handler.ReportFault(OfLoad(2, "later"));
        handler.ReportFault(OfLoad(1, "earlier"));

        handler.ClearFault(Mod);

        handler.GetFaultedMods().Should().BeEmpty();
        ModFault ended = handler.ReadFaults().Should().ContainSingle().Subject;
        (ended.First.Text, ended.IsCounted).Should().Be(("later", false));
    }

    /// <summary>
    /// Code that a load has left behind throws. The mod is there, so it is no mod that has left, and the fault is none
    /// of the load that runs.
    /// </summary>
    [Fact]
    public void AFaultOfALoadThatHasLeft_IsWrittenOnceAndChangesNothing()
    {
        var written = new StringWriter();
        var handler = new ModFaultHandler(new EngineLog(() => TextWriter.Null, () => written));
        handler.EndFaultsOf(Mod, 1, keepRecord: false);
        long revision = handler.Revision;

        handler.ReportFault(OfLoad(1, "late")).Should().BeFalse();
        handler.ReportFault(OfLoad(1, "later still")).Should().BeFalse();

        handler.ReadFaults().Should().BeEmpty();
        handler.Revision.Should().Be(revision);
        written.ToString().Should().Contain("late -- this version of the mod has been unloaded already").And.NotContain("later still");
        handler.ReportFault(OfLoad(2, "of the one that runs")).Should().BeTrue();
    }

    /// <summary>A host that gives no number can mean any load, so its word is taken for one of a load that is there.</summary>
    [Fact]
    public void AFaultWithoutANumber_IsNeverTakenForALateOne()
    {
        var handler = new ModFaultHandler();
        handler.EndFaultsOf(Mod, 0, keepRecord: false);

        handler.ReportFault(OfLoad(0, "of nobody knows which")).Should().BeTrue();

        handler.GetFaultedMods().Should().Equal(Mod);
    }

    private const string Mod = "tests.fault.loads";

    private static ModFaultReport OfLoad(int load, string text) => Faults.Report(Mod, text) with { ModLoad = load };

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
