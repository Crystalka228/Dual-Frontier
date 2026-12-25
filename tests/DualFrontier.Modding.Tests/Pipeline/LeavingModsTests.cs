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
    private const string Middle = "tests.leaving.middle";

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

    /// <summary>
    /// The mods that leave run on while the new ones start, and a handler of theirs can ask for a contract then. The
    /// object of a new one would be dead after a refusal, and its user would keep it.
    /// </summary>
    [Fact]
    public void AModThatRunsUntilTheCommit_IsNotGivenTheContractOfANewOne()
    {
        using var h = new ApplyHarness();
        ModManifest needsLibrary = Manifest(One, ModDependency.Required(Library));
        Contract? held = null;
        bool? foundOther = null;
        MustApply(
            h, h.Add(Library, api => api.PublishContract(new Contract("old"))),
            h.Add(One, api => api.Subscribe<Ping>(_ =>
            {
                api.TryGetContract(out held);
                foundOther = api.TryGetContract(out OtherContract? _);
            }), manifest: needsLibrary));
        h.AddVersion(Library, api =>
        {
            api.PublishContract(new Contract("refused"));
            api.PublishContract(new OtherContract());
            api.Publish(new Ping());
        });
        h.AddVersion(One, _ => throw new InvalidOperationException("deliberate Initialize failure"), manifest: needsLibrary);

        PipelineResult result = h.Exchange([Library, One], One, Library);

        result.Success.Should().BeFalse();
        held!.Of.Should().Be("old");
        foundOther.Should().BeFalse("the library that runs gives none");
    }

    /// <summary>
    /// What a mod asks for in its last code it wants to clean up. The object of the new version is not its own, but
    /// one of a mod that stays can hold something of it.
    /// </summary>
    [Fact]
    public void TheLastCodeOfAnOldVersion_IsNotGivenTheContractOfTheNewOne()
    {
        using var h = new ApplyHarness();
        IModApi? own = null;
        Contract? found = null;
        bool? foundTheOther = null;
        MustApply(
            h, h.Add(Library, api => api.PublishContract(new OtherContract())),
            h.Add(One, api =>
            {
                own = api;
                api.PublishContract(new Contract("old"));
            }, unload: () =>
            {
                own!.TryGetContract(out found);
                foundTheOther = own.TryGetContract(out OtherContract? _);
            }));
        h.AddVersion(One, api => api.PublishContract(new Contract("new")));

        h.Exchange([One], One).Success.Should().BeTrue();

        found.Should().BeNull();
        foundTheOther.Should().BeTrue();
        h.Contracts.TryGet(out Contract? now).Should().BeTrue();
        now!.Of.Should().Be("new");
    }

    [Fact]
    public void AModThatRunsUntilTheCommit_StillFindsTheContractsOfTheModsThatStay()
    {
        using var h = new ApplyHarness();
        Contract? held = null;
        MustApply(
            h, h.Add(Out, api => api.Subscribe<Ping>(_ => api.TryGetContract(out held))),
            h.Add(Library, api => api.PublishContract(new Contract(Library))));

        h.Exchange([h.Add(In, api => api.Publish(new Ping()))], Out).Success.Should().BeTrue();

        held.Should().NotBeNull();
    }

    /// <summary>
    /// The registry holds a replaced core system all the time, and a mod that leaves replaces it until the commit. The
    /// graph of the new mods is that of afterwards.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheCoreSystemOfAModThatLeaves_ComesBackWithTheCommit_AndNotWithARefusal(bool isRefused)
    {
        using var h = new ApplyHarness(new ApplyAgainstActiveModsTests.Bridge());
        var replacing = new ModManifest
        {
            Id = Out, Name = Out, Version = "1.0.0", Replaces = [typeof(ApplyAgainstActiveModsTests.Bridge).FullName!],
        };
        MustApply(h, h.Add(Out, _ => { }, manifest: replacing));
        h.Schedules<ApplyAgainstActiveModsTests.Bridge>().Should().BeFalse();
        h.AddVersion(Out, api =>
        {
            if (isRefused)
                api.RegisterWorldSeeder(_ => throw new InvalidOperationException("deliberate seeder failure"));
        });

        PipelineResult result = h.Exchange([Out], Out);

        result.Success.Should().Be(!isRefused, ApplyHarness.Describe(result));
        h.Schedules<ApplyAgainstActiveModsTests.Bridge>().Should().Be(!isRefused);
    }

    /// <summary>
    /// The contract of the refused version cannot be revoked here, so it stands in the way of the one that runs. That
    /// is the matter of one mod, and the others are shown again all the same.
    /// </summary>
    [Fact]
    public void AModWhoseContractsCannotBeShownAgain_IsAWarning_AndTheOthersAre()
    {
        using var h = new ApplyHarness(new ApplyHarnessOptions { RevokingContractsFails = true });
        MustApply(h, h.Add(Library, api => api.PublishContract(new Contract(Library))));
        MustApply(h, h.Add(Out, api => api.PublishContract(new OtherContract())));
        h.AddVersion(Out, api =>
        {
            api.PublishContract(new OtherContract());
            throw new InvalidOperationException("deliberate Initialize failure");
        });

        PipelineResult result = h.Exchange([Out], Out, Library);

        result.Errors.Should().ContainSingle().Which.Message.Should().Contain("deliberate Initialize failure");
        result.Warnings.Should().ContainSingle(warning => warning.ModId == Out && warning.Message.Contains("not given out any more"));
        h.ActiveIds().Should().Equal(Library, Out);
        h.Contracts.TryGet(out Contract? contract).Should().BeTrue();
        contract!.Of.Should().Be(Library);
    }

    /// <summary>
    /// A mod that stays publishes its own contract when it finds none, and so the one that runs on cannot be shown
    /// again. That is the end of that change: a later one hides anew, and the contracts from before it are found.
    /// </summary>
    [Fact]
    public void AfterAModCouldNotBeShownAgain_TheNextChangeStillFindsWhatWasThereBeforeIt()
    {
        using var h = new ApplyHarness();
        MustApply(
            h, h.Add(Library, api => api.PublishContract(new Contract(Library))),
            h.Add(One, api => api.Subscribe<Ping>(_ =>
            {
                if (!api.TryGetContract(out Contract? _))
                    api.PublishContract(new Contract(One));
            })));
        h.AddVersion(Library, api =>
        {
            api.Publish(new Ping());
            throw new InvalidOperationException("deliberate Initialize failure");
        });
        h.Exchange([Library], Library).Warnings.Should().ContainSingle(warning => warning.Message.Contains("not given out any more"));
        MustApply(h, h.Add(In, api => api.PublishContract(new OtherContract())));
        bool? found = null;
        MustApply(h, h.Add(Out, api => api.Subscribe<Ping>(_ => found = api.TryGetContract(out OtherContract? _))));
        h.AddVersion(Out, api => api.Publish(new Ping()));

        PipelineResult result = h.Exchange([Out], Out);

        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
        found.Should().BeTrue("the mod that gives it was there before this change");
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

    public enum WayOut
    {
        AtFaultBesideAModThatComesIn,
        AtFaultWithNothingThatComesIn,
        AnUnload,
        WellBesideAModThatComesIn,
    }

    /// <summary>
    /// The mod that stays holds the library by right, so its memory is no leak and nobody waits for it. It comes back
    /// when that mod leaves.
    /// </summary>
    [Theory]
    [InlineData(WayOut.AtFaultBesideAModThatComesIn, false)]
    [InlineData(WayOut.AtFaultWithNothingThatComesIn, false)]
    [InlineData(WayOut.AnUnload, false)]
    [InlineData(WayOut.WellBesideAModThatComesIn, false)]
    [InlineData(WayOut.AnUnload, true)]
    [InlineData(WayOut.WellBesideAModThatComesIn, true)]
    public void AModThatAStayingModNeeds_IsNotWaitedFor_AndComesBackWithThatOne(WayOut way, bool isOptional)
    {
        using var h = new ApplyHarness();
        WeakReference library = StartALibraryAndOneThatHoldsIt(h, new List<string>(), isOptional: isOptional);
        WeakReference one = ContextOf(h, One);
        if (way is WayOut.AtFaultBesideAModThatComesIn or WayOut.AtFaultWithNothingThatComesIn)
            h.Faults.ReportFault(Faults.Report(Library, "deliberate fault"));
        var steps = new List<(ModChangeStage, string?)>();
        var warnings = new List<ValidationWarning>();

        if (way == WayOut.AnUnload)
        {
            foreach (ModChangeStep step in h.Pipeline.UnloadInSteps(Library, warnings))
                steps.Add((step.Stage, step.ModId));
        }
        else
        {
            PipelineResult result = Exchange(
                h, steps, way == WayOut.AtFaultWithNothingThatComesIn ? [] : [h.Add(In, _ => { })],
                way == WayOut.WellBesideAModThatComesIn ? [Library] : []);
            result.Success.Should().BeTrue(ApplyHarness.Describe(result));
            warnings.AddRange(result.Warnings);
        }

        h.ActiveIds().Should().Contain(One).And.NotContain(Library);
        steps.Should().Contain((ModChangeStage.Unloading, Library)).And.NotContain((ModChangeStage.WaitingForMemory, Library));
        warnings.Should().BeEmpty();
        library.IsAlive.Should().BeTrue("the one that stays has to hold it for this to mean anything");

        h.Pipeline.UnloadMod(One).Should().BeEmpty();
        one.IsAlive.Should().BeFalse();
        ModUnloadAssertions.AssertAlcReleasedWithin(library, context: "the library, once nobody holds it");
    }

    public enum WayOfTwo
    {
        OneByOne,
        BothBesideAModThatComesIn,
        TheMiddleAtFault,
        TheLibraryAtFault,
    }

    /// <summary>
    /// The mod that stays holds an object of the middle one, and that object uses one of the library. It names the
    /// middle one alone, and still holds both by right, in whichever order they leave.
    /// </summary>
    [Theory]
    [InlineData(WayOfTwo.OneByOne)]
    [InlineData(WayOfTwo.BothBesideAModThatComesIn)]
    [InlineData(WayOfTwo.TheMiddleAtFault)]
    [InlineData(WayOfTwo.TheLibraryAtFault)]
    public void ALibraryHeldThroughAModThatHasLeft_IsNotWaitedFor_AndComesBackWithTheOneThatStays(WayOfTwo way)
    {
        using var h = new ApplyHarness();
        (WeakReference library, WeakReference middle) = StartAChainOfThree(h);
        var steps = new List<(ModChangeStage, string?)>();
        var warnings = new List<ValidationWarning>();

        if (way == WayOfTwo.OneByOne)
        {
            Unload(h, Middle, steps, warnings);
            Unload(h, Library, steps, warnings);
        }
        else
        {
            string? atFault = way switch
            {
                WayOfTwo.TheMiddleAtFault => Middle,
                WayOfTwo.TheLibraryAtFault => Library,
                _ => null,
            };
            if (atFault is not null)
                h.Faults.ReportFault(Faults.Report(atFault, "deliberate fault"));
            PipelineResult result = Exchange(h, steps, [h.Add(In, _ => { })], [Middle, Library]);
            result.Success.Should().BeTrue(ApplyHarness.Describe(result));
            warnings.AddRange(result.Warnings);
        }

        h.ActiveIds().Should().Contain(One).And.NotContain([Middle, Library]);
        steps.Should().NotContain([(ModChangeStage.WaitingForMemory, Middle), (ModChangeStage.WaitingForMemory, Library)]);
        warnings.Should().BeEmpty();
        (library.IsAlive, middle.IsAlive).Should().Be((true, true), "the one that stays has to hold them for this to mean anything");

        h.Pipeline.UnloadMod(One).Should().BeEmpty();
        ModUnloadAssertions.AssertAlcReleasedWithin(middle, context: "the middle one, once nobody holds it");
        ModUnloadAssertions.AssertAlcReleasedWithin(library, context: "the library, once nobody holds it");
    }

    /// <summary>
    /// Somebody who is no mod holds the middle one, so it stays in memory when the last mod that named it has left.
    /// From then on it holds nothing by right, and a new version of it does not change that.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnceNoActiveModNamesTheMiddleOne_TheLibraryIsWaitedFor(bool middleComesBack)
    {
        using var h = new ApplyHarness();
        (_, WeakReference middle) = StartAChainOfThree(h);
        object? leaked = middle.Target;
        var steps = new List<(ModChangeStage, string?)>();
        var warnings = new List<ValidationWarning>();
        Unload(h, Middle, steps, warnings);
        Unload(h, One, steps, warnings);
        if (middleComesBack)
            MustApply(h, h.Add(Middle, _ => { }), h.Add(One, _ => { }, manifest: Manifest(One, ModDependency.Optional(Middle))));
        steps.Clear();

        Unload(h, Library, steps, warnings);

        steps.Should().Contain((ModChangeStage.WaitingForMemory, Library));
        GC.KeepAlive(leaked);
    }

    /// <summary>The one that stays names the middle one and holds nothing of it, so that one is out of memory.</summary>
    [Fact]
    public void OnceTheMiddleOneIsOutOfMemory_TheLibraryIsWaitedFor()
    {
        using var h = new ApplyHarness();
        (_, WeakReference middle) = StartAChainOfThree(h, holdsIt: false);
        var steps = new List<(ModChangeStage, string?)>();
        var warnings = new List<ValidationWarning>();
        Unload(h, Middle, steps, warnings);
        ModUnloadAssertions.AssertAlcReleasedWithin(middle, context: "the middle one, which nobody holds");

        Unload(h, Library, steps, warnings);

        steps.Should().Contain((ModChangeStage.WaitingForMemory, Library));
    }

    /// <summary>
    /// The new version of the dependent names the library too, and it never met the one that has left. So what still
    /// holds that one is a leak, and the author hears of it.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALeakOfAModThatIsExchangedWithItsDependent_IsTold(bool leaks)
    {
        using var h = new ApplyHarness();
        ModManifest needsLibrary = Manifest(One, ModDependency.Required(Library));
        MustApply(h, h.Add(Library, _ => { }), h.Add(One, _ => { }, manifest: needsLibrary));
        object? leaked = leaks ? ContextOf(h, Library).Target : null;
        h.AddVersion(Library, _ => { });
        h.AddVersion(One, _ => { }, manifest: needsLibrary);

        PipelineResult result = h.Exchange([Library, One], One, Library);

        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
        if (leaks)
        {
            result.Warnings.Should().ContainSingle(
                warning => warning.ModId == Library && warning.Kind == ValidationWarningKind.MemoryNotReleased);
        }
        else
        {
            result.Warnings.Should().BeEmpty();
        }
        GC.KeepAlive(leaked);
    }

    /// <summary>
    /// A null type stands for whatever no stage foresees. What the mod at fault left behind is looked after on this
    /// way out too.
    /// </summary>
    [Fact]
    public void AnUnforeseenThrow_StillWaitsForAModAtFault()
    {
        using var h = new ApplyHarness();
        MustApply(h, h.Add(Library, _ => { }));
        h.Faults.ReportFault(Faults.Report(Library, "deliberate fault"));
        var steps = new List<(ModChangeStage, string?)>();
        string broken = h.Add(In, _ => { }, declaredSystems: [null!]);

        PipelineResult result = Exchange(h, steps, [broken], []);

        result.Errors.Should().ContainSingle().Which.Message.Should().Contain("Apply failed");
        result.UnloadedAtFault.Should().Equal(Library);
        steps.Should().Contain((ModChangeStage.WaitingForMemory, Library));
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

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ContextOf(ApplyHarness h, string modId)
        => new(h.Pipeline.GetActiveModForTests(modId)!.Context);

    private static ModManifest Manifest(string modId, params ModDependency[] needs)
        => new() { Id = modId, Name = modId, Version = "1.0.0", Dependencies = needs };

    // In a frame of its own, so that the test holds nothing of the two.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference StartALibraryAndOneThatHoldsIt(
        ApplyHarness h, List<string> left, bool needsIt = true, bool holdsIt = true, bool isOptional = false)
    {
        MustApply(h, h.Add(Library, _ => { }, unload: () => left.Add(Library)));
        object context = h.Pipeline.GetActiveModForTests(Library)!.Context;
        object? held = holdsIt ? context : null;
        MustApply(h, h.Add(
            One, _ => GC.KeepAlive(held), unload: () => left.Add(One),
            manifest: needsIt
                ? Manifest(One, isOptional ? ModDependency.Optional(Library) : ModDependency.Required(Library))
                : null));
        return new WeakReference(context);
    }

    /// <summary>
    /// The middle one needs the library and gives a contract that uses an object of it; the one that stays holds the
    /// contract and names the middle one alone.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Library, WeakReference Middle) StartAChainOfThree(ApplyHarness h, bool holdsIt = true)
    {
        MustApply(h, h.Add(Library, _ => { }));
        WeakReference library = ContextOf(h, Library);
        MustApply(h, h.Add(
            Middle, api => api.PublishContract(new ContractThatUses(library.Target!, h.Loader.TryGetLoaded(Middle)!.Context)),
            manifest: Manifest(Middle, ModDependency.Required(Library))));
        ContractThatUses? held = null;
        MustApply(h, h.Add(
            One, api =>
            {
                if (holdsIt)
                    api.TryGetContract(out held);
            }, unload: () => GC.KeepAlive(held),
            manifest: Manifest(One, ModDependency.Optional(Middle))));
        return (library, ContextOf(h, Middle));
    }

    // Gives up at the first wait: that it begins is what the tests ask.
    private static void Unload(
        ApplyHarness h, string modId, List<(ModChangeStage, string?)> steps, List<ValidationWarning> warnings)
    {
        foreach (ModChangeStep step in h.Pipeline.UnloadInSteps(modId, warnings))
        {
            steps.Add((step.Stage, step.ModId));
            if (step.Stage == ModChangeStage.WaitingForMemory)
                break;
        }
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

    private sealed record OtherContract : IModContract;

    private sealed record ContractThatUses(object OfTheLibrary, object OfItsOwn) : IModContract;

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
