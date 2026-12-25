using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Bus;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Modding;
using DualFrontier.Contracts.Sdk;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Modding;
using DualFrontier.Core.Scheduling;
using DualFrontier.Modding.Tests.Weather;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// A mod is exchanged for another version of itself in one transaction (MOD_OS_ARCHITECTURE section 8.3, the commit
/// guarantee): the new version is loaded and started beside the one that runs, and only when all of it has worked
/// is the earlier one released. Whatever refuses the new version, the earlier one goes on with its state.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class ReplaceTransactionTests
{
    private const string Mod = "tests.replace.mod";
    private const string Before = "tests.replace.before";
    private const string After = "tests.replace.after";
    private const string User = "tests.replace.user";
    private const string Weather = "dualfrontier.weather";

    private static readonly string TokenType = typeof(M72UnloadTestEvent).FullName!;

    /// <summary>What refuses the new version, in the order of the stages.</summary>
    public enum Refusal
    {
        TheFileIsGone,
        TheManifestIsUnreadable,
        TheValidation,
        ItsInitializeThrows,
        TwoWritersInTheGraph,
        ASystemThrowsInItsStart,
        ASeederThrows,
    }

    public static TheoryData<Refusal> EveryRefusal() => new(Enum.GetValues<Refusal>());

    // ---- A refusal ----

    [Theory]
    [MemberData(nameof(EveryRefusal))]
    public void ARefusedReload_LeavesTheOldVersionRunning(Refusal stage)
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        Start(h, Before, new Trace(), api => api.RegisterSystem(_ => new NeighbourSystem()));
        var old = new Trace();
        Start(h, Mod, old, contract: new Contract("old"));
        Start(h, After, new Trace());
        LoadedMod running = h.Pipeline.GetActiveModForTests(Mod)!;
        h.Contracts.TryGet(out Contract? contract).Should().BeTrue();
        ManagedStore<Kept> store = h.Registry.Resolve<Kept>(Mod)!;
        var entity = new EntityId(7, 1);
        store.Add(entity, new Kept { Value = 42 });
        h.Pipeline.GetKernelCapabilitiesForTests().RegisterOwner("mod." + Mod, running.Load, typeof(M72UnloadTestEvent).Assembly);
        var refused = new Trace();

        PipelineResult result = h.Exchange([PathOfARefusedVersion(h, mods, stage, refused)], Mod);

        result.Success.Should().BeFalse("something has to refuse it for this to mean anything");
        result.ReleasedModIds.Should().BeEmpty();
        result.Warnings.Should().BeEmpty();
        h.ActiveIds().Should().Equal(Before, Mod, After);
        h.Pipeline.GetActiveModForTests(Mod).Should().BeSameAs(running);
        h.Loader.TryGetLoaded(Mod).Should().BeSameAs(running);
        h.Loader.TryGetCandidate(Mod).Should().BeNull();
        (old.Disposed, old.Unloaded).Should().Be((0, 0));

        h.Tick();
        h.Services.Pawns.Publish(new Ping());
        (old.Ticks, old.Pings).Should().Be((1, 2), "its system and its own handler each hear an event once");
        (refused.Ticks, refused.Pings).Should().Be((0, 0));
        h.Contracts.TryGet(out Contract? afterwards).Should().BeTrue();
        afterwards.Should().BeSameAs(contract);
        h.Pipeline.GetKernelCapabilitiesForTests().Owns("mod." + Mod, TokenType).Should().BeTrue();
        h.Pipeline.GetKernelCapabilitiesForTests().OwnerOf(TokenType).Should().Be("mod." + Mod);
        h.Registry.Resolve<Kept>(Mod).Should().BeSameAs(store);
        store.TryGet(entity, out Kept? kept).Should().BeTrue();
        kept!.Value.Should().Be(42);

        // The next graph is built anew, so a system that the registry has lost shows only now.
        Start(h, User, new Trace());
        h.Tick();
        old.Ticks.Should().Be(2);
    }

    [Theory]
    [InlineData(Refusal.ItsInitializeThrows, false)]
    [InlineData(Refusal.TwoWritersInTheGraph, false)]
    [InlineData(Refusal.ASystemThrowsInItsStart, true)]
    [InlineData(Refusal.ASeederThrows, true)]
    public void AfterARefusal_WhatTheNewVersionHadStarted_HasLeftOnce(Refusal stage, bool hadStarted)
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        Start(h, Before, new Trace(), api => api.RegisterSystem(_ => new NeighbourSystem()));
        Start(h, Mod, new Trace());
        var refused = new Trace();

        h.Exchange([PathOfARefusedVersion(h, mods, stage, refused)], Mod).Success.Should().BeFalse();

        (refused.Disposed, refused.Unloaded).Should().Be((1, 1));
        refused.Started.Should().Be(hadStarted ? 1 : 0);
        h.Registry.SystemsOf(h.Registry.UnitsInForce()).Should().HaveCount(2, "one of the neighbour, one of the mod");
    }

    /// <summary>The candidate finds neither, because the mod that gives them is about to go.</summary>
    [Fact]
    public void AfterARefusal_TheContractAndTheLedger_AnswerForTheOldVersionAgain()
    {
        using var h = new ApplyHarness();
        Start(h, Mod, new Trace(), contract: new Contract("old"));
        int load = h.Pipeline.GetActiveModForTests(Mod)!.Load;
        KernelCapabilityRegistry ledger = h.Pipeline.GetKernelCapabilitiesForTests();
        ledger.RegisterOwner("mod." + Mod, load, typeof(M72UnloadTestEvent).Assembly);
        (bool Contract, bool Owns)? seen = null;
        h.AddVersion(Mod, api =>
        {
            seen = (api.TryGetContract(out Contract? _), ledger.Owns("mod." + Mod, TokenType));
            api.PublishContract(new Contract("new"));
            throw new InvalidOperationException("deliberate Initialize failure");
        });

        h.Exchange([Mod], Mod).Success.Should().BeFalse();

        seen.Should().Be((false, false));
        h.Contracts.TryGet(out Contract? contract).Should().BeTrue();
        contract!.Version.Should().Be("old");
        ledger.Owns("mod." + Mod, TokenType).Should().BeTrue();
    }

    [Theory]
    [InlineData(Refusal.ASystemThrowsInItsStart)]
    [InlineData(Refusal.ASeederThrows)]
    public void ARefusalAfterTheSystemsStarted_SaysThatTheWorldMayHaveChanged(Refusal stage)
        => Refused(stage).WorldMayHaveChanged.Should().BeTrue();

    [Theory]
    [InlineData(Refusal.TheFileIsGone)]
    [InlineData(Refusal.TheManifestIsUnreadable)]
    [InlineData(Refusal.TheValidation)]
    [InlineData(Refusal.ItsInitializeThrows)]
    [InlineData(Refusal.TwoWritersInTheGraph)]
    public void AnEarlierOne_DoesNot(Refusal stage) => Refused(stage).WorldMayHaveChanged.Should().BeFalse();

    /// <summary>The error is that of a whole graph, and the player has to hear which mod it is.</summary>
    [Fact]
    public void ASystemThatThrowsInItsStart_IsReportedUnderItsMod()
        => Refused(Refusal.ASystemThrowsInItsStart).Errors.Should().ContainSingle().Which.ModId.Should().Be(Mod);

    /// <summary>
    /// The version on the disk lays its component out in another way than the data in the world, so it cannot come
    /// in. The binding of the type that runs must not be lost over that.
    /// </summary>
    [Fact]
    public void AComponentWithAnotherLayout_RefusesTheReload_AndTheOldBindingStillResolves()
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        string path = WriteVersion(mods, typeof(int));
        h.Apply(path).Success.Should().BeTrue();
        uint before = RefuseAnotherLayout(h, mods, path);

        // The same layout goes in, under the same id.
        WriteVersion(mods, typeof(int));
        PipelineResult accepted = h.Exchange([path], Mod);
        accepted.Success.Should().BeTrue(ApplyHarness.Describe(accepted));
        accepted.Warnings.Should().BeEmpty("nothing holds the version that has left");
        Type newState = h.Registry.ComponentTypesOf(Mod).Should().ContainSingle().Subject;
        h.World.Registry!.TryGetCachedId(newState, out uint adopted).Should().BeTrue();
        adopted.Should().Be(before);
    }

    // In a frame of its own: a type of the version that runs would keep its memory behind the next exchange.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static uint RefuseAnotherLayout(ApplyHarness h, TemporaryMods mods, string path)
    {
        Type state = h.Registry.ComponentTypesOf(Mod).Should().ContainSingle().Subject;
        h.World.Registry!.TryGetCachedId(state, out uint before).Should().BeTrue();

        WriteVersion(mods, typeof(int), typeof(int));
        PipelineResult refused = h.Exchange([path], Mod);

        refused.Errors.Should().ContainSingle().Which.Kind.Should().Be(ValidationErrorKind.ComponentRegistrationFailed);
        refused.Errors[0].Message.Should().Contain("different layout");
        h.ActiveIds().Should().Equal(Mod);
        h.World.Registry.TryGetCachedId(state, out uint after).Should().BeTrue();
        after.Should().Be(before);
        h.Registry.ComponentTypesOf(Mod).Should().Equal(state);
        return before;
    }

    // ---- The commit and the release ----

    [Fact]
    public void AReload_KeepsTheHandlersOfTheNewVersion()
    {
        using var h = new ApplyHarness();
        var old = new Trace();
        var fresh = new Trace();
        Start(h, Mod, old, contract: new Contract("old"));
        AddVersion(h, Mod, fresh, contract: new Contract("new"));

        PipelineResult result = h.Exchange([Mod], Mod);

        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
        result.LoadedModIds.Should().Equal(Mod);
        result.ReleasedModIds.Should().Equal(Mod);
        h.Services.Pawns.Publish(new Ping());
        h.Tick();
        (fresh.Pings, fresh.Ticks).Should().Be((2, 1));
        (old.Pings, old.Ticks).Should().Be((0, 0));
        h.Contracts.TryGet(out Contract? contract).Should().BeTrue();
        contract!.Version.Should().Be("new");
        h.Registry.UnitsInForce().Should().ContainSingle().Which.Should().BeSameAs(h.Pipeline.GetActiveModForTests(Mod)!.Unit);
        h.Loader.TryGetLoaded(Mod).Should().BeSameAs(h.Pipeline.GetActiveModForTests(Mod));
    }

    /// <summary>
    /// Nothing of what runs is let go before what replaces it has worked (ENGINE_LIFECYCLE_AND_TRANSACTIONS section
    /// 1.1, atomic commit, best-effort reclaim).
    /// </summary>
    [Fact]
    public void TheNewVersionStartsBeforeTheOldOneIsDisposed()
    {
        using var h = new ApplyHarness();
        var order = new List<string>();
        Start(h, Mod, new Trace(note: what => order.Add("old " + what)));
        order.Clear();
        AddVersion(h, Mod, new Trace(note: what => order.Add("new " + what)), api => api.RegisterWorldSeeder(_ => order.Add("new seeded")));

        h.Exchange([Mod], Mod).Success.Should().BeTrue();

        order.Should().Equal("new initialized", "new started", "new seeded", "old disposed", "old unloaded");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AReloadWithItsDependents_IsAllOrNothing(bool isRefused)
    {
        using var h = new ApplyHarness();
        ModManifest needsMod = Manifest(User, ModDependency.Required(Mod));
        Trace old = new(), oldUser = new(), fresh = new(), freshUser = new();
        Start(h, Mod, old, contract: new Contract("old"));
        h.Apply(h.Add(User, api => Register(api, oldUser, contract: null, withSystem: false), manifest: needsMod))
            .Success.Should().BeTrue();
        AddVersion(h, Mod, fresh, contract: new Contract("new"));
        string? found = null;
        h.AddVersion(User, api =>
        {
            found = api.TryGetContract(out Contract? contract) ? contract!.Version : null;
            if (isRefused)
                throw new InvalidOperationException("deliberate Initialize failure");
            Register(api, freshUser, contract: null, withSystem: false);
        }, manifest: needsMod);

        PipelineResult result = h.Exchange([Mod, User], Mod, User);

        result.Success.Should().Be(!isRefused, ApplyHarness.Describe(result));
        found.Should().Be("new", "the dependent of a new version is given what that one gives");
        result.ReleasedModIds.Should().Equal(isRefused ? [] : [User, Mod], "a dependent leaves before what it depends on");
        h.ActiveIds().Should().Equal(Mod, User);
        h.Services.Pawns.Publish(new Ping());
        (old.Pings, oldUser.Pings).Should().Be(isRefused ? (2, 1) : (0, 0));
        (fresh.Pings, freshUser.Pings).Should().Be(isRefused ? (0, 0) : (2, 1));
    }

    /// <summary>The mod that is loaded anew is the last in the order of the active ones, as after a take-out and a put-in.</summary>
    [Fact]
    public void AReloadedMod_StandsBehindThoseThatStayed()
    {
        using var h = new ApplyHarness();
        Start(h, Mod, new Trace());
        h.Apply(h.Add(After, _ => { })).Success.Should().BeTrue();
        AddVersion(h, Mod, new Trace());

        h.Exchange([Mod], Mod).Success.Should().BeTrue();

        h.ActiveIds().Should().Equal(After, Mod);
    }

    [Fact]
    public void AnIdThatIsNotActive_CannotLeave_AndIsPassedOver()
    {
        using var h = new ApplyHarness();

        PipelineResult result = h.Exchange([h.Add(Mod, _ => { })], Mod, "tests.replace.nobody");

        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
        result.ReleasedModIds.Should().BeEmpty();
        h.ActiveIds().Should().Equal(Mod);
    }

    /// <summary>The rows of the ledger are those of the files, so the mod is one of the disk here.</summary>
    [Fact]
    public void TheLedgerRowsOfAMod_ComeAndGoWithTheirLoad()
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        const string Owner = "mod." + Mod, Readable = Mod + ".Readable";
        KernelCapabilityRegistry ledger = h.Pipeline.GetKernelCapabilitiesForTests();
        string path = mods.Write(Mod, "regular");
        new WrittenAssembly(Mod).WithReadableComponent(Readable).WithEntryPoint(Mod + ".Entry").SaveTo(path);
        h.Apply(path).Success.Should().BeTrue();
        int before = h.Pipeline.GetActiveModForTests(Mod)!.Load;
        ledger.Owns(Owner, before, Readable).Should().BeTrue();

        h.Exchange([path], Mod).Success.Should().BeTrue();

        int after = h.Pipeline.GetActiveModForTests(Mod)!.Load;
        after.Should().BeGreaterThan(before);
        ledger.Owns(Owner, before, Readable).Should().BeFalse();
        ledger.Owns(Owner, after, Readable).Should().BeTrue();
        ledger.OwnerOf(Readable).Should().Be(Owner);
        h.Pipeline.UnloadMod(Mod).Should().BeEmpty();
        ledger.OwnerOf(Readable).Should().BeNull();
    }

    // ---- The native side knows a mod by its id ----

    [Fact]
    public void AnExchange_DoesNotCallTheNativeUnload()
    {
        const uint EventType = 0x7E57_0001;
        using var h = new ApplyHarness();
        Start(h, Mod, new Trace());
        SubscribeNatively(EventType, Mod);
        AddVersion(h, Mod, new Trace());

        h.Exchange([Mod], Mod).Success.Should().BeTrue();
        SubscribersCount(EventType).Should().Be(1, "the mod as a unit has stayed");

        h.AddVersion(Mod, _ => throw new InvalidOperationException("deliberate Initialize failure"));
        h.Exchange([Mod], Mod).Success.Should().BeFalse();
        SubscribersCount(EventType).Should().Be(1, "and so it has when a version of it is refused");
        h.Pipeline.UnloadMod(Mod);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheLastVersionThatLeaves_Does(bool forAnotherMod)
    {
        const uint EventType = 0x7E57_0002;
        using var h = new ApplyHarness();
        Start(h, Mod, new Trace());
        SubscribeNatively(EventType, Mod);

        if (forAnotherMod)
            h.Exchange([h.Add(After, _ => { })], Mod).Success.Should().BeTrue();
        else
            h.Pipeline.UnloadMod(Mod);

        SubscribersCount(EventType).Should().Be(0);
    }

    // ---- Memory ----

    [Fact]
    public void AReload_ReleasesTheOldVersion_AndItsMemoryComesBack()
    {
        using var weather = new WeatherHarness();
        weather.ApplyWeatherPair().Success.Should().BeTrue();
        weather.Tick(5);
        WeakReference before = ContextOf(weather.Pipeline);

        PipelineResult result = Exchange(weather.Pipeline, [WeatherHarness.WeatherPath], Weather);

        result.Success.Should().BeTrue(WeatherHarness.Describe(result));
        result.Warnings.Should().BeEmpty();
        before.IsAlive.Should().BeFalse("the apply waits for it");
        weather.Tick(20);
        weather.World.EntityCount.Should().Be(1, "the new version goes on with the weather it finds");
    }

    [Fact]
    public void FiftyReloads_LeaveOne()
    {
        using var weather = new WeatherHarness();
        weather.ApplyWeatherPair().Success.Should().BeTrue();
        var contexts = new List<WeakReference>();
        for (int i = 0; i < 50; i++)
        {
            contexts.Add(ContextOf(weather.Pipeline));
            weather.Tick(1);
            Exchange(weather.Pipeline, [WeatherHarness.WeatherPath], Weather).Warnings.Should().BeEmpty();
        }

        contexts.Should().OnlyContain(context => !context.IsAlive);
        ContextOf(weather.Pipeline).IsAlive.Should().BeTrue();
    }

    /// <summary>A refused version starts its systems, and one beside it breaks behind that.</summary>
    [Fact]
    public void FiftyRefusedReloads_LeaveNoLoadContext()
    {
        using var h = new ApplyHarness();
        h.Apply(WeatherHarness.ContractsPath, WeatherHarness.WeatherPath).Success.Should().BeTrue();
        WeakReference running = ContextOf(h.Pipeline);
        var contexts = new List<WeakReference>();
        for (int i = 0; i < 50; i++)
        {
            h.Add(User, api => api.RegisterWorldSeeder(_ =>
            {
                contexts.Add(ContextOfTheCandidate(h));
                throw new InvalidOperationException("deliberate seeder failure");
            }));
            h.Exchange([WeatherHarness.WeatherPath, User], Weather).Success.Should().BeFalse();
        }

        contexts.Should().HaveCount(50);
        foreach (WeakReference context in contexts)
            ModUnloadAssertions.AssertAlcReleasedWithin(context, context: "a refused version");
        running.IsAlive.Should().BeTrue();
        h.Pipeline.GetActiveModForTests(Weather).Should().NotBeNull();
    }

    // ---- Interrupted ----

    /// <summary>Every step is the last one once. The mod has one version afterwards, and the other one has left whole.</summary>
    [Fact]
    public void AnApplyThatIsAbandoned_LeavesOneVersion_WhateverTheStep()
    {
        bool ended = false;
        bool hasStoppedBehindTheCommit = false;
        for (int steps = 0; !ended; steps++)
        {
            using var h = new ApplyHarness();
            Trace old = new(), fresh = new();
            Start(h, Mod, old);
            AddVersion(h, Mod, fresh, api => api.RegisterWorldSeeder(_ => { }));
            ModIntegrationPipeline.ApplyRun run = h.Pipeline.BeginApply([Mod], [Mod]);
            for (int i = 0; i < steps && !ended; i++)
                ended = !run.Advance();
            bool isCommitted = fresh.IsRunningIn(h, Mod);
            hasStoppedBehindTheCommit |= isCommitted && !ended;

            run.Abandon().Should().BeEmpty();

            string at = $"after {steps} steps";
            (Trace left, Trace runs) = isCommitted ? (old, fresh) : (fresh, old);
            left.Disposed.Should().Be(left.Initialized, at);
            (runs.Disposed, runs.Unloaded).Should().Be((0, 0), at);
            if (left.Initialized > 0)
                left.Unloaded.Should().Be(1, at);
            h.ActiveIds().Should().Equal([Mod], at);
            h.Tick();
            h.Services.Pawns.Publish(new Ping());
            (runs.Ticks, runs.Pings, left.Ticks, left.Pings).Should().Be((1, 2, 0, 0), at);
            h.Pipeline.UnloadMod(Mod).Should().BeEmpty("the end of the run lets others in again");
            runs.Disposed.Should().Be(1, at);
        }
        hasStoppedBehindTheCommit.Should().BeTrue();
    }

    [Fact]
    public void AnAbandonBehindTheCommit_StillDisposesTheOldVersions_AndUnloadsNothingActive()
    {
        using var h = new ApplyHarness();
        ModIntegrationPipeline.ApplyRun? run = null;
        var stillToGo = new List<int>();
        Trace fresh = new(), freshUser = new();
        Trace old = new(note: CountWhenUnloaded), oldUser = new(note: CountWhenUnloaded);
        Start(h, Mod, old);
        Start(h, User, oldUser, withSystem: false);
        AddVersion(h, Mod, fresh);
        AddVersion(h, User, freshUser, withSystem: false);
        run = h.Pipeline.BeginApply([Mod, User], [Mod, User]);
        AdvanceTo(run, ModChangeStage.Unloading);
        run.Leaving.Should().HaveCount(2, "the step is announced, and nothing is released before it");

        run.Abandon().Should().BeEmpty();

        run.Result.Should().BeNull();
        (old.Disposed, old.Unloaded, oldUser.Unloaded).Should().Be((1, 1, 1));
        (fresh.Disposed, fresh.Unloaded, freshUser.Unloaded).Should().Be((0, 0, 0));
        h.ActiveIds().Should().Equal(Mod, User);
        h.Registry.UnitsInForce().Should().HaveCount(2);
        run.Abandon().Should().BeEmpty();
        old.Disposed.Should().Be(1);
        stillToGo.Should().Equal([1, 0], "a mod is off the list before its last code runs, so that nothing releases it twice");

        void CountWhenUnloaded(string what)
        {
            if (what == "unloaded")
                stillToGo.Add(run!.Leaving.Count);
        }
    }

    /// <summary>A null stands for whatever no step foresees. A refusal here would unload what has just become active.</summary>
    [Fact]
    public void AThrowBehindTheCommit_IsAWarning_AndTheNewVersionStaysActive()
    {
        using var h = new ApplyHarness();
        Trace old = new(), fresh = new();
        Start(h, Mod, old);
        AddVersion(h, Mod, fresh);
        ModIntegrationPipeline.ApplyRun run = h.Pipeline.BeginApply([Mod], [Mod]);
        AdvanceTo(run, ModChangeStage.Unloading);
        run.ReleasedContexts.Add((Mod, null!));

        while (run.Advance())
            Thread.Sleep(run.Next.Pause);

        run.Result!.Success.Should().BeTrue();
        run.Result.Warnings.Should().ContainSingle().Which.Kind.Should().Be(ValidationWarningKind.UnloadIncomplete);
        h.ActiveIds().Should().Equal(Mod);
        fresh.IsRunningIn(h, Mod).Should().BeTrue();
        (old.Disposed, fresh.Disposed).Should().Be((1, 0));
        h.Apply().Success.Should().BeTrue("the run has ended");
    }

    /// <summary>The null stands for whatever no step foresees, and behind it there is still a mod to release.</summary>
    [Fact]
    public void AThrowInTheMiddleOfTheReleases_StillReleasesTheRest()
    {
        using var h = new ApplyHarness();
        Trace old = new();
        Start(h, Mod, old);
        ModIntegrationPipeline.ApplyRun run = h.Pipeline.BeginApply([h.Add(After, _ => { })], [Mod]);
        AdvanceTo(run, ModChangeStage.Unloading);
        run.Leaving.Insert(0, null!);

        while (run.Advance())
            Thread.Sleep(run.Next.Pause);

        run.Result!.Success.Should().BeTrue();
        run.Result.Warnings.Should().ContainSingle().Which.Kind.Should().Be(ValidationWarningKind.UnloadIncomplete);
        (old.Disposed, old.Unloaded).Should().Be((1, 1));
        h.ActiveIds().Should().Equal(After);
    }

    /// <summary>The batch has left with the refusal, and what is given up is only the wait for a mod at fault.</summary>
    [Fact]
    public void ARefusedApplyThatIsAbandonedInItsWait_ReleasesTheBatchOnce()
    {
        using var h = new ApplyHarness();
        Trace refused = new();
        Start(h, Before, new Trace());
        h.Faults.ReportFault(Faults.Report(Before, "deliberate fault"));
        h.Add(Mod, api =>
        {
            Register(api, refused, contract: null);
            throw new InvalidOperationException("deliberate Initialize failure");
        }, unload: refused.NoteUnload);
        ModIntegrationPipeline.ApplyRun run = h.Pipeline.BeginApply([Mod]);
        AdvanceTo(run, ModChangeStage.WaitingForMemory);
        run.Decided!.Success.Should().BeFalse();
        (refused.Disposed, refused.Unloaded).Should().Be((1, 1));

        run.Abandon().Should().BeEmpty();

        (refused.Disposed, refused.Unloaded).Should().Be((1, 1));
        h.ActiveIds().Should().BeEmpty();
        h.Apply().Success.Should().BeTrue("the run has ended");
    }

    // ---- Events ----

    /// <summary>
    /// The bus has no version of a mod to hide, so what a candidate publishes while it starts is heard by the version
    /// that runs too, and a refusal does not call it back.
    /// </summary>
    [Fact]
    public void WhatACandidatePublishesInItsInitialize_ReachesOneHandlerOfEachVersion_AndTheOldOneRunsOnAfterARefusal()
    {
        using var h = new ApplyHarness();
        Trace old = new(), refused = new();
        Start(h, Mod, old, withSystem: false);
        h.AddVersion(Mod, api =>
        {
            Register(api, refused, contract: null, withSystem: false);
            api.Publish(new Ping());
            throw new InvalidOperationException("deliberate Initialize failure");
        });

        h.Exchange([Mod], Mod).Success.Should().BeFalse();

        (old.Pings, refused.Pings).Should().Be((1, 1));
        h.Services.Pawns.Publish(new Ping());
        (old.Pings, refused.Pings).Should().Be((2, 1));
    }

    [Fact]
    public void AQueuedEventOfARefusedCandidate_NeverReachesTheOldVersion()
    {
        using var h = new ApplyHarness();
        int heard = 0;
        h.Apply(h.Add(Mod, api => api.Subscribe<Later>(_ => heard++))).Success.Should().BeTrue();
        h.AddVersion(Mod, api =>
        {
            api.Publish(new Later());
            api.RegisterWorldSeeder(context =>
            {
                context.Publish(new Later());
                throw new InvalidOperationException("deliberate seeder failure");
            });
        });
        h.Services.Pawns.Publish(new Later());

        h.Exchange([Mod], Mod).Success.Should().BeFalse();
        h.Services.FlushDeferred();

        heard.Should().Be(1, "the event of the host stays in the queue");
    }

    [Fact]
    public void AQueuedEventOfAReleasedVersion_IsDropped()
    {
        using var h = new ApplyHarness();
        int heard = 0;
        IModApi? kept = null;
        h.Apply(h.Add(Mod, api => kept = api)).Success.Should().BeTrue();
        kept!.Publish(new Later());
        h.AddVersion(Mod, api =>
        {
            api.Subscribe<Later>(_ => heard++);
            api.Publish(new Later());
        });

        h.Exchange([Mod], Mod).Success.Should().BeTrue();
        h.Services.FlushDeferred();

        heard.Should().Be(1, "the new version hears its own");
    }

    public enum WayOut
    {
        TheReleaseBehindACommit,
        TheDiscardOfARefusedVersion,
        AnUnload,
        AFault,
    }

    /// <summary>
    /// The last code of a load is <c>OnDispose</c> of its systems and <c>IMod.Unload</c>. What it queues is of that
    /// load and leaves with it, and a static handler that it takes off is its own and not the equal one of the
    /// version that runs on.
    /// </summary>
    [Theory]
    [InlineData(WayOut.TheReleaseBehindACommit)]
    [InlineData(WayOut.TheDiscardOfARefusedVersion)]
    [InlineData(WayOut.AnUnload)]
    [InlineData(WayOut.AFault)]
    public void TheLastCodeOfALoad_RunsInAContextOfItsLoad(WayOut way)
    {
        using var h = new ApplyHarness();
        IEventBus bus = h.Services.Pawns;
        int heard = 0;
        bus.Subscribe<Later>(_ => heard++);
        var seen = new List<(string? ModId, int Load)>();
        _heardByTheStaticHandler = 0;
        bool leavingIsTheNewOne = way == WayOut.TheDiscardOfARefusedVersion;
        h.Apply(h.Add(
            Mod, api => RegisterOneWithLastWords(api, bus, leavingIsTheNewOne ? null : seen),
            unload: leavingIsTheNewOne ? null : LastWords(bus, seen))).Success.Should().BeTrue();
        int leaving = h.Pipeline.GetActiveModForTests(Mod)!.Load + (leavingIsTheNewOne ? 1 : 0);

        switch (way)
        {
            case WayOut.AnUnload:
                h.Pipeline.UnloadMod(Mod).Should().BeEmpty();
                break;
            case WayOut.AFault:
                h.Faults.ReportFault(Faults.Report(Mod, "deliberate fault"));
                h.Apply().UnloadedAtFault.Should().Equal(Mod);
                break;
            default:
                h.AddVersion(Mod, api =>
                {
                    RegisterOneWithLastWords(api, bus, leavingIsTheNewOne ? seen : null);
                    if (leavingIsTheNewOne)
                        api.RegisterWorldSeeder(_ => throw new InvalidOperationException("deliberate seeder failure"));
                }, unload: leavingIsTheNewOne ? LastWords(bus, seen) : null);
                h.Exchange([Mod], Mod).Success.Should().Be(!leavingIsTheNewOne);
                break;
        }

        seen.Should().Equal((Mod, leaving), (Mod, leaving));
        SystemExecutionContext.Current.Should().BeNull();
        h.Services.FlushDeferred();
        heard.Should().Be(0, "a queued event of a load leaves with it");
        bus.Publish(new Ping());
        _heardByTheStaticHandler.Should().Be(way is WayOut.AnUnload or WayOut.AFault ? 0 : 1);
    }

    /// <summary>
    /// The API of a mod is closed by then, and a <see cref="SystemBase"/> reaches the bus past it. Left there, the
    /// handler would run code of a mod that is gone and keep its memory.
    /// </summary>
    [Theory]
    [InlineData(WayOut.TheReleaseBehindACommit)]
    [InlineData(WayOut.TheDiscardOfARefusedVersion)]
    [InlineData(WayOut.AnUnload)]
    [InlineData(WayOut.AFault)]
    public void AHandlerThatTheLastCodeSubscribes_LeavesWithTheLoad(WayOut way)
    {
        using var h = new ApplyHarness();
        int heard = 0, subscribed = 0;
        void Subscribe()
        {
            subscribed++;
            h.Services.Pawns.Subscribe<Ping>(_ => heard++);
        }

        LeaveBy(way, h, api => api.RegisterSystem(_ => new SystemWithLastWords(Subscribe)), Subscribe)
            .Should().BeEmpty();

        subscribed.Should().Be(2, "one from the system and one from the mod");
        h.Services.Pawns.Publish(new Ping());
        heard.Should().Be(0);
    }

    /// <summary>
    /// The author of a mod hears that its clean-up broke half way. Everything else of the mod leaves all the same,
    /// and only words are kept of the exception: its type can be one of the mod, which would then stay in memory.
    /// </summary>
    [Theory]
    [InlineData(WayOut.TheReleaseBehindACommit)]
    [InlineData(WayOut.TheDiscardOfARefusedVersion)]
    [InlineData(WayOut.AnUnload)]
    [InlineData(WayOut.AFault)]
    public void AThrowInTheLastCode_IsSaid_AndTheRestLeavesAllTheSame(WayOut way)
    {
        using var h = new ApplyHarness();
        Trace trace = new();
        int othersDisposed = 0;

        IReadOnlyList<ValidationWarning> warnings = LeaveBy(way, h, api =>
        {
            api.RegisterSystem(_ => new TracedSystem(trace));
            api.RegisterSystem(_ => new ThrowsInItsLastCode());
            api.RegisterSystem(_ => new SystemWithLastWords(() => othersDisposed++));
        }, () => throw new InvalidOperationException("deliberate Unload failure"), withComponent: true);

        warnings.Should().HaveCount(2).And.OnlyContain(
            warning => warning.ModId == Mod && warning.Kind == ValidationWarningKind.UnloadIncomplete
                && warning.Message.Contains($"mod '{Mod}'"));
        string kindOfThrow = typeof(InvalidOperationException).FullName!;
        warnings[0].Message.Should().Contain(nameof(ThrowsInItsLastCode)).And.Contain($"{kindOfThrow}: deliberate OnDispose failure");
        warnings[1].Message.Should().Contain("IMod.Unload").And.Contain($"{kindOfThrow}: deliberate Unload failure");
        string whichOne = way switch
        {
            WayOut.TheReleaseBehindACommit => "an earlier version of ",
            WayOut.TheDiscardOfARefusedVersion => "a refused version of ",
            _ => "",
        };
        warnings.Should().OnlyContain(
            warning => warning.Message.Contains($" of {whichOne}mod '{Mod}' threw"), "another version may run on");
        (trace.Disposed, othersDisposed).Should().Be((1, 1));
    }

    /// <summary>
    /// The numbers of the unload chain (MOD_OS_ARCHITECTURE section 9.4, the unload chain) and of the discard
    /// (section 8.3, the commit guarantee) are an order. The last code of a mod finds its contract revoked and its
    /// managed store empty, whichever way it leaves, and the graph that is in force without the mod does not wait for
    /// it: only the plain unload builds one, and does so behind <c>OnDispose</c>.
    /// </summary>
    [Theory]
    [InlineData(WayOut.TheReleaseBehindACommit)]
    [InlineData(WayOut.TheDiscardOfARefusedVersion)]
    [InlineData(WayOut.AnUnload)]
    [InlineData(WayOut.AFault)]
    public void WhatALoadHasRegistered_IsGoneBeforeItsLastCodeRuns(WayOut way)
    {
        using var h = new ApplyHarness();
        var entity = new EntityId(7, 1);
        IModApi? own = null;
        ModSubScheduler? unit = null;
        ManagedStore<Kept>? store = null;
        var seen = new List<(bool Contract, bool Kept, bool IsClosed, bool IsScheduled)>();
        void Look() => seen.Add((
            own!.TryGetContract(out Contract? _), store!.TryGet(entity, out Kept? _), unit!.IsClosed,
            h.Schedules<SystemWithLastWords>()));

        LeaveBy(way, h, api =>
        {
            own = api;
            unit = h.Registry.UnitsInForce()[^1];
            api.PublishContract(new Contract("of the one that leaves"));
            api.RegisterManagedComponent<Kept>();
            store = unit.Resolve<Kept>(Mod);
            store!.Add(entity, new Kept());
            api.RegisterSystem(_ => new SystemWithLastWords(Look));
        }, Look).Should().BeEmpty();

        bool isScheduledInOnDispose = way is WayOut.AnUnload or WayOut.AFault;
        seen.Should().Equal((false, false, true, isScheduledInOnDispose), (false, false, true, false));
    }

    [Fact]
    public void ASeederOfTheNewVersion_SeesTheStoresOfItsOwnLoad()
    {
        using var h = new ApplyHarness();
        Start(h, Mod, new Trace());
        ManagedStore<Kept> old = h.Registry.Resolve<Kept>(Mod)!;
        ManagedStore<Kept>? seen = null;
        int load = 0;
        AddVersion(h, Mod, new Trace(), api => api.RegisterWorldSeeder(_ =>
        {
            seen = SystemExecutionContext.Current!.ResolveManagedStore<Kept>();
            load = SystemExecutionContext.Current.ModLoad;
        }));

        h.Exchange([Mod], Mod).Success.Should().BeTrue();

        seen.Should().NotBeNull().And.NotBeSameAs(old);
        seen.Should().BeSameAs(h.Registry.Resolve<Kept>(Mod));
        load.Should().Be(h.Pipeline.GetActiveModForTests(Mod)!.Load);
    }

    /// <summary>
    /// What <c>OnDispose</c> empties must be its own. The stores of the version that leaves are closed by then, and
    /// those of the version that runs answer to the same id.
    /// </summary>
    [Fact]
    public void TheLastCodeOfAnEarlierVersion_IsNotGivenTheStoreOfTheNewOne()
    {
        using var h = new ApplyHarness();
        bool isAsked = false;
        ManagedStore<Kept>? seen = null;
        h.Apply(h.Add(Mod, api =>
        {
            api.RegisterManagedComponent<Kept>();
            api.RegisterSystem(_ => new SystemWithLastWords(() =>
            {
                isAsked = true;
                seen = SystemExecutionContext.Current!.ResolveManagedStore<Kept>();
            }));
        })).Success.Should().BeTrue();
        h.AddVersion(Mod, api => api.RegisterManagedComponent<Kept>());

        h.Exchange([Mod], Mod).Success.Should().BeTrue();

        isAsked.Should().BeTrue();
        seen.Should().BeNull();
        h.Registry.Resolve<Kept>(Mod).Should().NotBeNull("there is one that it could have been given");
    }

    /// <summary>The same for a handler that the mod itself has subscribed, while a new version starts beside it.</summary>
    [Fact]
    public void AHandlerOfTheVersionThatRuns_SeesTheStoreOfItsOwnLoad()
    {
        using var h = new ApplyHarness();
        ManagedStore<Kept>? seen = null;
        h.Apply(h.Add(Mod, api =>
        {
            api.RegisterManagedComponent<Kept>();
            api.Subscribe<Ping>(_ => seen = SystemExecutionContext.Current!.ResolveManagedStore<Kept>());
        })).Success.Should().BeTrue();
        ManagedStore<Kept> own = h.Registry.Resolve<Kept>(Mod)!;
        h.AddVersion(Mod, api =>
        {
            api.RegisterManagedComponent<Kept>();
            api.Publish(new Ping());
        });

        h.Exchange([Mod], Mod).Success.Should().BeTrue();

        seen.Should().BeSameAs(own);
    }

    // ---- The words of a warning ----

    [Fact]
    public void TheTwoWarnings_SpeakOfAnEarlierVersion_WhenTheModStillRuns()
    {
        using var h = new ApplyHarness(new ApplyHarnessOptions { RevokingContractsFails = true });
        Start(h, Mod, new Trace());
        object held = h.Pipeline.GetActiveModForTests(Mod)!.Context;
        AddVersion(h, Mod, new Trace());

        PipelineResult result = h.Exchange([Mod], Mod);

        result.Success.Should().BeTrue();
        result.Warnings.Select(warning => warning.Kind)
            .Should().Equal(ValidationWarningKind.UnloadIncomplete, ValidationWarningKind.MemoryNotReleased);
        result.Warnings.Should().OnlyContain(warning =>
            warning.ModId == Mod && warning.Message.Contains($"an earlier version of mod '{Mod}'")
            && !warning.Message.Contains("not active") && !warning.Message.Contains("removed from the active set"));
        GC.KeepAlive(held);
    }

    [Fact]
    public void AWarningOfADiscard_SpeaksOfTheRefusedVersion()
    {
        using var h = new ApplyHarness(new ApplyHarnessOptions { RevokingContractsFails = true });
        Start(h, Mod, new Trace());
        h.AddVersion(Mod, _ => throw new InvalidOperationException("deliberate Initialize failure"));

        PipelineResult result = h.Exchange([Mod], Mod);

        result.Warnings.Should().ContainSingle().Which.Message
            .Should().Contain($"a refused version of mod '{Mod}'").And.NotContain("not active");
    }

    // ---- The mods of these tests ----

    private static PipelineResult Refused(Refusal stage)
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        Start(h, Before, new Trace(), api => api.RegisterSystem(_ => new NeighbourSystem()));
        Start(h, Mod, new Trace());
        PipelineResult result = h.Exchange([PathOfARefusedVersion(h, mods, stage, new Trace())], Mod);
        result.Success.Should().BeFalse();
        return result;
    }

    private static string PathOfARefusedVersion(ApplyHarness h, TemporaryMods mods, Refusal stage, Trace trace)
    {
        switch (stage)
        {
            case Refusal.TheFileIsGone:
                return mods.Write(Mod, "regular", "Nothing.dll", "Nothing.Mod");
            case Refusal.TheManifestIsUnreadable:
                string directory = mods.Write(Mod, "regular");
                File.WriteAllText(Path.Combine(directory, TestManifest.FileName), "{ \"id\": ");
                return directory;
            case Refusal.TheValidation:
                return h.AddVersion(Mod, api => Register(api, trace, null), [typeof(NeighbourSystem), typeof(NeighboursRival)]);
            default:
                return h.AddVersion(Mod, api =>
                {
                    Register(api, trace, new Contract("refused"));
                    if (stage == Refusal.TwoWritersInTheGraph)
                        api.RegisterSystem(_ => new NeighboursRival());
                    if (stage == Refusal.ASystemThrowsInItsStart)
                        api.RegisterSystem(_ => new ThrowingSystem());
                    if (stage == Refusal.ASeederThrows)
                        api.RegisterWorldSeeder(_ => throw new InvalidOperationException("deliberate seeder failure"));
                    if (stage == Refusal.ItsInitializeThrows)
                        throw new InvalidOperationException("deliberate Initialize failure");
                }, unload: () => trace.NoteUnload());
        }
    }

    private static void Start(
        ApplyHarness h, string modId, Trace trace, Action<IModApi>? more = null, Contract? contract = null, bool? withSystem = null)
    {
        PipelineResult result = h.Apply(h.Add(modId, api =>
        {
            Register(api, trace, contract, withSystem ?? modId == Mod);
            more?.Invoke(api);
        }, unload: trace.NoteUnload));
        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
    }

    private static void AddVersion(
        ApplyHarness h, string modId, Trace trace, Action<IModApi>? more = null, Contract? contract = null, bool? withSystem = null)
        => h.AddVersion(modId, api =>
        {
            Register(api, trace, contract, withSystem ?? modId == Mod);
            more?.Invoke(api);
        }, unload: trace.NoteUnload);

    /// <summary>A handler of the mod, and with a system all that a mod can register besides.</summary>
    private static void Register(IModApi api, Trace trace, Contract? contract, bool withSystem = true)
    {
        trace.NoteInitialize();
        api.Subscribe<Ping>(_ => trace.Pings++);
        if (contract is not null)
            api.PublishContract(contract);
        if (!withSystem)
            return;
        api.RegisterComponent<State>();
        api.RegisterManagedComponent<Kept>();
        api.RegisterSystem(_ => new TracedSystem(trace));
    }

    /// <summary>
    /// Starts <see cref="Mod"/> with <paramref name="initialize"/> and <paramref name="unload"/>, lets that load
    /// leave, and returns the warnings of the change.
    /// </summary>
    private static IReadOnlyList<ValidationWarning> LeaveBy(
        WayOut way, ApplyHarness h, Action<IModApi> initialize, Action unload, bool withComponent = false)
    {
        void InitializeTheOneThatLeaves(IModApi api)
        {
            if (withComponent)
                api.RegisterComponent<State>();
            initialize(api);
        }

        if (way == WayOut.TheDiscardOfARefusedVersion)
        {
            h.Apply(h.Add(Mod, _ => { })).Success.Should().BeTrue();
            h.AddVersion(Mod, api =>
            {
                InitializeTheOneThatLeaves(api);
                api.RegisterWorldSeeder(_ => throw new InvalidOperationException("deliberate seeder failure"));
            }, unload: unload);
            PipelineResult refused = h.Exchange([Mod], Mod);
            refused.Success.Should().BeFalse();
            return refused.Warnings;
        }

        PipelineResult started = h.Apply(h.Add(Mod, InitializeTheOneThatLeaves, unload: unload));
        started.Success.Should().BeTrue(ApplyHarness.Describe(started));
        switch (way)
        {
            case WayOut.AnUnload:
                return h.Pipeline.UnloadMod(Mod);
            case WayOut.AFault:
                h.Faults.ReportFault(Faults.Report(Mod, "deliberate fault"));
                return h.Apply().Warnings;
            default:
                h.AddVersion(Mod, _ => { });
                PipelineResult exchanged = h.Exchange([Mod], Mod);
                exchanged.Success.Should().BeTrue(ApplyHarness.Describe(exchanged));
                return exchanged.Warnings;
        }
    }

    private static void RegisterOneWithLastWords(IModApi api, IEventBus bus, List<(string?, int)>? seen)
        => api.RegisterSystem(_ => new SystemWithLastWords(seen is null ? null : LastWords(bus, seen)));

    private static Action LastWords(IEventBus bus, List<(string?, int)> seen) => () =>
    {
        seen.Add((SystemExecutionContext.Current?.ModId, SystemExecutionContext.Current?.ModLoad ?? 0));
        bus.Publish(new Later());
        bus.Unsubscribe<Ping>(HearStatically);
    };

    private static int _heardByTheStaticHandler;

    // Two loads of a system whose class is in the default context have one and the same handler here.
    private static void HearStatically(Ping _) => _heardByTheStaticHandler++;

    private static string WriteVersion(TemporaryMods mods, params Type[] fields)
    {
        string path = mods.Write(Mod, "regular");
        new WrittenAssembly(Mod)
            .WithComponent(Mod + ".State", out Type state, fields)
            .WithEntryPoint(Mod + ".Entry", registers: state)
            .SaveTo(path);
        return path;
    }

    private static ModManifest Manifest(string modId, params ModDependency[] needs)
        => new() { Id = modId, Name = modId, Version = "1.0.0", Dependencies = needs };

    private static void AdvanceTo(ModIntegrationPipeline.ApplyRun run, ModChangeStage stage)
    {
        bool goesOn = run.Advance();
        while (goesOn && run.Next.Stage != stage)
            goesOn = run.Advance();
        goesOn.Should().BeTrue($"the apply has a step {stage}");
    }

    private static PipelineResult Exchange(ModIntegrationPipeline pipeline, IReadOnlyList<string> paths, params string[] leaving)
    {
        ModIntegrationPipeline.ApplyRun run = pipeline.BeginApply(paths, leaving);
        while (run.Advance())
            Thread.Sleep(run.Next.Pause);
        return run.Result!;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ContextOf(ModIntegrationPipeline pipeline)
        => new(pipeline.GetActiveModForTests(Weather)!.Context);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ContextOfTheCandidate(ApplyHarness h)
        => new(h.Loader.TryGetCandidate(Weather)!.Context);

    private static void SubscribeNatively(uint eventType, string modId)
        => df_bus_subscribe_normal(eventType, ModUnloadInterop.HashModId(modId), 1, 0).Should().NotBe(0);

    private static int SubscribersCount(uint eventType) => df_bus_subscriber_count_normal(eventType);

    [DllImport("DualFrontier.Core.Native", CallingConvention = CallingConvention.Cdecl)]
    private static extern ulong df_bus_subscribe_normal(uint typeId, uint modId, nint callback, nint userData);

    [DllImport("DualFrontier.Core.Native", CallingConvention = CallingConvention.Cdecl)]
    private static extern int df_bus_subscriber_count_normal(uint typeId);

    /// <summary>What the code of one version did, seen from the test.</summary>
    private sealed class Trace(Action<string>? note = null)
    {
        public int Initialized;
        public int Started;
        public int Ticks;
        public int Pings;
        public int Disposed;
        public int Unloaded;

        public void NoteInitialize()
        {
            Initialized++;
            note?.Invoke("initialized");
        }

        public void NoteStart()
        {
            Started++;
            note?.Invoke("started");
        }

        public void NoteDispose()
        {
            Disposed++;
            note?.Invoke("disposed");
        }

        public void NoteUnload()
        {
            Unloaded++;
            note?.Invoke("unloaded");
        }

        public bool IsRunningIn(ApplyHarness h, string modId)
        {
            foreach (SystemBase system in h.Pipeline.GetActiveModForTests(modId)!.Unit!.Systems)
            {
                if (system is TracedSystem traced && ReferenceEquals(traced.Trace, this))
                    return true;
            }
            return false;
        }
    }

    public sealed record Ping : IEvent;

    [Deferred]
    public sealed record Later : IEvent;

    private sealed record Contract(string Version) : IModContract;

    public struct State : IComponent { public int Value; }

    public struct NeighbourState : IComponent { public int Value; }

    [ManagedStorage]
    public sealed class Kept : IComponent { public int Value; }

    [SystemAccess(reads: new Type[0], writes: new[] { typeof(State) })]
    [TickRate(TickRates.REALTIME)]
    private sealed class TracedSystem(Trace trace) : SystemBase
    {
        public Trace Trace => trace;

        protected override void OnInitialize()
        {
            trace.NoteStart();
            Services.Pawns.Subscribe<Ping>(_ => trace.Pings++);
        }

        public override void Update(float delta) => trace.Ticks++;

        protected override void OnDispose() => trace.NoteDispose();
    }

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.REALTIME)]
    private sealed class ThrowsInItsLastCode : SystemBase
    {
        public override void Update(float delta) { }

        protected override void OnDispose() => throw new InvalidOperationException("deliberate OnDispose failure");
    }

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.REALTIME)]
    private sealed class SystemWithLastWords(Action? lastWords) : SystemBase
    {
        protected override void OnInitialize() => Services.Pawns.Subscribe<Ping>(HearStatically);

        public override void Update(float delta) { }

        protected override void OnDispose() => lastWords?.Invoke();
    }

    [SystemAccess(reads: new Type[0], writes: new[] { typeof(NeighbourState) })]
    [TickRate(TickRates.REALTIME)]
    private sealed class NeighbourSystem : ISimulationSystem
    {
        public void Initialize(ISystemContext context) { }
        public void Tick(ISystemContext context) { }
        public void OnDispose() { }
    }

    [SystemAccess(reads: new Type[0], writes: new[] { typeof(NeighbourState) })]
    [TickRate(TickRates.REALTIME)]
    private sealed class NeighboursRival : ISimulationSystem
    {
        public void Initialize(ISystemContext context) { }
        public void Tick(ISystemContext context) { }
        public void OnDispose() { }
    }

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.REALTIME)]
    private sealed class ThrowingSystem : ISimulationSystem
    {
        public void Initialize(ISystemContext context) => throw new InvalidOperationException("deliberate system failure");
        public void Tick(ISystemContext context) { }
        public void OnDispose() { }
    }
}
