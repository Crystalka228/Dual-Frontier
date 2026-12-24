using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Modding;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// A mod that leaves with an apply runs until the commit, and what comes must not notice it: it is hidden from the
/// batch, neither answers it nor stands in its way, and is there again when the batch is refused
/// (MOD_OS_ARCHITECTURE section 8.3, the commit guarantee). A mod at fault leaves before all others.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class LeavingModsTests
{
    private const string Out = "tests.leaving.out";
    private const string In = "tests.leaving.in";
    private const string Library = "tests.leaving.library";
    private const string One = "tests.leaving.one";

    private static readonly string TokenType = typeof(M72UnloadTestEvent).FullName!;

    [Fact]
    public void OutLeaves_AndInPublishesTheSameContract()
    {
        using var h = new ApplyHarness();
        MustApply(h, h.Add(Out, api => api.PublishContract(new Contract(Out))));
        bool found = true;

        PipelineResult result = h.Exchange([h.Add(In, api =>
        {
            found = api.TryGetContract(out Contract? _);
            api.PublishContract(new Contract(In));
        })], Out);

        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
        result.ReleasedModIds.Should().Equal(Out);
        found.Should().BeFalse("the object of a mod that goes would be dead behind the commit");
        h.Contracts.TryGet(out Contract? contract).Should().BeTrue();
        contract!.Of.Should().Be(In);
        h.ActiveIds().Should().Equal(In);
    }

    [Fact]
    public void TheNewVersionDropsAContract_AndItsDependentFindsNone()
    {
        using var h = new ApplyHarness();
        ModManifest needsLibrary = Manifest(One, ModDependency.Required(Library));
        MustApply(h, h.Add(Library, api => api.PublishContract(new Contract(Library))), h.Add(One, _ => { }, manifest: needsLibrary));
        h.AddVersion(Library, _ => { });
        bool? found = null;
        h.AddVersion(One, api => found = api.TryGetContract(out Contract? _), manifest: needsLibrary);

        PipelineResult result = h.Exchange([Library, One], Library, One);

        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
        found.Should().BeFalse();
        h.Contracts.TryGet(out Contract? _).Should().BeFalse();
    }

    [Fact]
    public void OutLeaves_AndInClaimsTheSameManagedComponent()
    {
        using var h = new ApplyHarness();
        MustApply(h, h.Add(Out, api => api.RegisterManagedComponent<Shelf>()));

        PipelineResult result = h.Exchange([h.Add(In, api => api.RegisterManagedComponent<Shelf>())], Out);

        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
        h.Registry.ComponentTypesOf(In).Should().Equal(typeof(Shelf));
        h.Registry.ComponentTypesOf(Out).Should().BeEmpty();
    }

    [Fact]
    public void TheLedgerNamesInAsTheOwner_WhileOutIsLeaving()
    {
        using var h = new ApplyHarness();
        KernelCapabilityRegistry ledger = h.Pipeline.GetKernelCapabilitiesForTests();
        MustApply(h, h.Add(Out, _ => { }));
        ledger.RegisterOwner("mod." + Out, LoadOf(h, Out), typeof(M72UnloadTestEvent).Assembly);
        string? before = ledger.OwnerOf(TokenType);
        (string? Without, string? With) during = default;

        PipelineResult result = h.Exchange([h.Add(In, _ =>
        {
            during.Without = ledger.OwnerOf(TokenType);
            ledger.RegisterOwner("mod." + In, h.Loader.TryGetLoaded(In)!.Load, typeof(M72UnloadTestEvent).Assembly);
            during.With = ledger.OwnerOf(TokenType);
        })], Out);

        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
        before.Should().Be("mod." + Out);
        during.Should().Be((null, "mod." + In));
        ledger.OwnerOf(TokenType).Should().Be("mod." + In, "the release of the other one takes its own rows alone");
    }

    [Fact]
    public void AfterARefusal_OutAnswersAgain_AndInIsGone()
    {
        using var h = new ApplyHarness();
        KernelCapabilityRegistry ledger = h.Pipeline.GetKernelCapabilitiesForTests();
        int pings = 0;
        MustApply(h, h.Add(Out, api =>
        {
            api.PublishContract(new Contract(Out));
            api.RegisterManagedComponent<Shelf>();
            api.Subscribe<Ping>(_ => pings++);
        }));
        ledger.RegisterOwner("mod." + Out, LoadOf(h, Out), typeof(M72UnloadTestEvent).Assembly);

        PipelineResult result = h.Exchange([h.Add(In, api =>
        {
            api.PublishContract(new Contract(In));
            api.RegisterManagedComponent<Shelf>();
            throw new InvalidOperationException("deliberate Initialize failure");
        })], Out);

        result.Success.Should().BeFalse();
        result.Warnings.Should().BeEmpty();
        h.ActiveIds().Should().Equal(Out);
        h.Contracts.TryGet(out Contract? contract).Should().BeTrue();
        contract!.Of.Should().Be(Out);
        h.Registry.ComponentTypesOf(Out).Should().Equal(typeof(Shelf));
        h.Registry.Resolve<Shelf>(Out).Should().NotBeNull();
        h.Registry.ComponentTypesOf(In).Should().BeEmpty();
        ledger.OwnerOf(TokenType).Should().Be("mod." + Out);
        h.Services.Pawns.Publish(new Ping());
        pings.Should().Be(1);

        // It blocks a newcomer again as well.
        h.Apply(h.Add(In, api => api.PublishContract(new Contract(In)))).Errors
            .Should().ContainSingle().Which.Message.Should().Contain($"already published by mod '{Out}'");
    }

    /// <summary>A mod that stays writes what the new one writes: that one is judged against the mods that stay, and only them.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ANewWriter_IsJudgedAgainstTheModsThatStay(bool otherWriterLeaves)
    {
        using var h = new ApplyHarness();
        MustApply(h, h.Add(Out, api => api.RegisterSystem(_ => new WriterOfOut()), [typeof(WriterOfOut)]));

        PipelineResult result = h.Exchange(
            [h.Add(In, api => api.RegisterSystem(_ => new WriterOfIn()), [typeof(WriterOfIn)])],
            otherWriterLeaves ? [Out] : []);

        result.Success.Should().Be(otherWriterLeaves, ApplyHarness.Describe(result));
        h.ActiveIds().Should().Equal(otherWriterLeaves ? In : Out);
    }

    // ---- A mod at fault ----

    /// <summary>
    /// The library leaves first, and the version of its dependent that runs still holds what the library gave it. That
    /// is no leak: the dependent leaves with the same apply.
    /// </summary>
    [Fact]
    public void AModAtFault_LeavesBeforeItsDependentIsReleased_AndNoLeakIsReported()
    {
        using var h = new ApplyHarness();
        var left = new List<string>();
        WeakReference context = StartALibraryAndOneThatHoldsIt(h, left);
        h.Faults.ReportFault(Faults.Report(Library, "deliberate fault"));
        h.AddVersion(Library, _ => { });
        h.AddVersion(One, _ => { }, manifest: Manifest(One, ModDependency.Required(Library)));
        var steps = new List<(ModChangeStage, string?)>();

        PipelineResult result = Exchange(h, steps, [Library, One], [One, Library]);

        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
        result.Warnings.Should().BeEmpty();
        result.UnloadedAtFault.Should().Equal(Library);
        result.ReleasedModIds.Should().Equal(One);
        left.Should().Equal(Library, One);
        context.IsAlive.Should().BeFalse();
        h.ActiveIds().Should().Equal(Library, One);
        h.Faults.ReadFaults().Should().BeEmpty("the library is there again");
        steps.IndexOf((ModChangeStage.WaitingForMemory, Library))
            .Should().BeGreaterThan(steps.IndexOf((ModChangeStage.Unloading, One)), "it can come back only then");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AfterARefusal_ADrainedModThatAStayingModNeeds_IsNotWaitedFor(bool isNeeded)
    {
        using var h = new ApplyHarness();
        WeakReference context = StartALibraryAndOneThatHoldsIt(h, new List<string>(), needsIt: isNeeded, holdsIt: isNeeded);
        h.Faults.ReportFault(Faults.Report(Library, "deliberate fault"));
        h.AddVersion(One, _ => throw new InvalidOperationException("deliberate Initialize failure"));
        var steps = new List<(ModChangeStage, string?)>();

        PipelineResult result = Exchange(h, steps, [One], [One]);

        result.Success.Should().BeFalse();
        result.UnloadedAtFault.Should().Equal(Library);
        result.Warnings.Should().BeEmpty("the one that stays holds the objects of the library by right");
        steps.Contains((ModChangeStage.WaitingForMemory, Library)).Should().Be(!isNeeded);
        h.ActiveIds().Should().Equal(One);
        context.IsAlive.Should().Be(isNeeded);
    }

    /// <summary>
    /// The last code of a mod that leaves can break one that stays. The commit is behind them by then, so that one is
    /// stopped at once and leaves with the next change.
    /// </summary>
    [Fact]
    public void AModThatStays_AndFaultsDuringARelease_LeavesWithTheNextApply()
    {
        using var h = new ApplyHarness();
        MustApply(
            h, h.Add(Library, api => api.Subscribe<Ping>(_ => throw new InvalidOperationException("deliberate handler fault"))),
            h.Add(Out, _ => { }, unload: () => h.Services.Pawns.Publish(new Ping())));

        PipelineResult result = h.Exchange([h.Add(In, _ => { })], Out);

        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
        result.UnloadedAtFault.Should().BeEmpty();
        h.ActiveIds().Should().Equal(Library, In);
        h.Pipeline.GetModsAtFault().Should().Equal(Library);
        h.Apply().UnloadedAtFault.Should().Equal(Library);
    }

    /// <summary>The new mod may take what a mod at fault had, because that one has left for good.</summary>
    [Fact]
    public void AModAtFaultThatIsToLeaveAnyway_IsNamedOnce()
    {
        using var h = new ApplyHarness();
        MustApply(h, h.Add(Out, api => api.PublishContract(new Contract(Out))));
        h.Faults.ReportFault(Faults.Report(Out, "deliberate fault"));

        PipelineResult result = h.Exchange([h.Add(In, api => api.PublishContract(new Contract(In)))], Out);

        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
        result.UnloadedAtFault.Should().Equal(Out);
        result.ReleasedModIds.Should().BeEmpty();
    }

    // ---- The mods of these tests ----

    private static void MustApply(ApplyHarness h, params string[] paths)
    {
        PipelineResult result = h.Apply(paths);
        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
    }

    private static int LoadOf(ApplyHarness h, string modId) => h.Pipeline.GetActiveModForTests(modId)!.Load;

    private static ModManifest Manifest(string modId, params ModDependency[] needs)
        => new() { Id = modId, Name = modId, Version = "1.0.0", Dependencies = needs };

    // In a frame of its own, so that the test holds nothing of the two.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference StartALibraryAndOneThatHoldsIt(
        ApplyHarness h, List<string> left, bool needsIt = true, bool holdsIt = true)
    {
        MustApply(h, h.Add(Library, _ => { }, unload: () => left.Add(Library)));
        object context = h.Pipeline.GetActiveModForTests(Library)!.Context;
        object? held = holdsIt ? context : null;
        MustApply(h, h.Add(
            One, _ => GC.KeepAlive(held), unload: () => left.Add(One),
            manifest: needsIt ? Manifest(One, ModDependency.Required(Library)) : null));
        return new WeakReference(context);
    }

    private static PipelineResult Exchange(
        ApplyHarness h, List<(ModChangeStage, string?)> steps, string[] paths, string[] leaving)
    {
        ModIntegrationPipeline.ApplyRun run = h.Pipeline.BeginApply(paths, leaving);
        while (run.Advance())
        {
            steps.Add((run.Next.Stage, run.Next.ModId));
            Thread.Sleep(run.Next.Pause);
        }
        return run.Result!;
    }

    private sealed record Contract(string Of) : IModContract;

    private sealed record Ping : IEvent;

    [ManagedStorage]
    public sealed class Shelf : IComponent { }

    public struct Written : IComponent { public int Value; }

    [SystemAccess(reads: new Type[0], writes: new[] { typeof(Written) })]
    [TickRate(TickRates.REALTIME)]
    private sealed class WriterOfOut : Core.ECS.SystemBase
    {
        public override void Update(float delta) { }
    }

    [SystemAccess(reads: new Type[0], writes: new[] { typeof(Written) })]
    [TickRate(TickRates.REALTIME)]
    private sealed class WriterOfIn : Core.ECS.SystemBase
    {
        public override void Update(float delta) { }
    }
}
