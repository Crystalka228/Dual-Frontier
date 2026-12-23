using System;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Modding;
using DualFrontier.Contracts.Sdk;
using Xunit;
using TickRates = DualFrontier.Contracts.Attributes.TickRates;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// When a mod may use which part of its API (MOD_OS_ARCHITECTURE section 4.1, registration
/// semantics): it registers while <c>IMod.Initialize</c> runs, it uses the bus and the contracts until
/// its unload begins, and after that it adds nothing.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class ModApiStageTests
{
    private const string Keeper = "tests.api.keeper";
    private const string Bystander = "tests.api.bystander";

    /// <summary>The members of the API that add something to the host.</summary>
    public enum Member
    {
        RegisterComponent,
        RegisterManagedComponent,
        RegisterSystem,
        RegisterSystemByFactory,
        RegisterWorldSeeder,
        Subscribe,
        Publish,
        PublishContract,
    }

    public static TheoryData<Member> Registrations() => new()
    {
        Member.RegisterComponent, Member.RegisterManagedComponent, Member.RegisterSystem,
        Member.RegisterSystemByFactory, Member.RegisterWorldSeeder,
    };

    public static TheoryData<Member> UsableWhileActive() => new()
    {
        Member.Subscribe, Member.Publish, Member.PublishContract,
    };

    public static TheoryData<Member> Everything()
    {
        var all = new TheoryData<Member>();
        foreach (Member member in Enum.GetValues<Member>())
            all.Add(member);
        return all;
    }

    [Theory]
    [MemberData(nameof(Registrations))]
    public void ARegistrationAfterInitialize_IsRefused_AndSaysSo(Member member)
    {
        using var h = new ApplyHarness();
        IModApi api = ApplyKeeper(h);

        Action late = () => Use(api, member);

        late.Should().Throw<InvalidOperationException>()
            .WithMessage($"*{Keeper}*{NameOf(member)}*Initialize*");
        h.Registry.ComponentTypesOf(Keeper).Should().BeEmpty();
        h.Registry.GetAllSystems().Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(UsableWhileActive))]
    public void TheBusAndTheContracts_StayOpenWhileTheModIsActive(Member member)
    {
        using var h = new ApplyHarness();
        IModApi api = ApplyKeeper(h);

        Action use = () => Use(api, member);

        use.Should().NotThrow();
    }

    /// <summary>
    /// Queued for the next Apply, the seeder would fail the batch of a mod that has nothing to do
    /// with it.
    /// </summary>
    [Fact]
    public void ALateSeederOfAnActiveMod_DoesNotReachTheApplyOfAnother()
    {
        using var h = new ApplyHarness();
        IModApi api = ApplyKeeper(h);
        Action late = () => api.RegisterWorldSeeder(
            _ => throw new InvalidOperationException("deliberate late seeder"));
        late.Should().Throw<InvalidOperationException>().WithMessage("*RegisterWorldSeeder*");

        PipelineResult result = h.Apply(h.Add(Bystander, _ => { }));

        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
    }

    /// <summary><c>IMod.Unload</c> runs when the registrations of the mod are already out.</summary>
    [Theory]
    [MemberData(nameof(Everything))]
    public void NothingCanBeAddedFromUnload(Member member)
    {
        using var h = new ApplyHarness();
        IModApi? api = null;
        Exception? refusal = null;
        h.Apply(h.Add(
            Keeper,
            given => api = given,
            unload: () => refusal = Record.Exception(() => Use(api!, member)))).Success.Should().BeTrue();

        h.Pipeline.UnloadMod(Keeper);

        refusal.Should().BeOfType<InvalidOperationException>()
            .Which.Message.Should().Contain(Keeper).And.Contain(NameOf(member)).And.Contain("released");
    }

    [Fact]
    public void AModOfARefusedBatch_CannotComeBackToLifeInItsUnload()
    {
        using var h = new ApplyHarness();
        IModApi? api = null;
        int handled = 0;
        LateSystem.Ticks = 0;
        h.Apply(h.Add(
            Keeper,
            given =>
            {
                api = given;
                throw new InvalidOperationException("deliberate Initialize failure");
            },
            unload: () =>
            {
                Record.Exception(() => api!.Subscribe<Signal>(_ => handled++));
                Record.Exception(() => api!.RegisterSystem<LateSystem>());
            })).Success.Should().BeFalse();

        h.Services.Pawns.Publish(new Signal());
        h.Apply(h.Add(Bystander, _ => { })).Success.Should().BeTrue();
        h.Tick();

        handled.Should().Be(0);
        LateSystem.Ticks.Should().Be(0);
    }

    /// <summary>Applies a mod that registers nothing and returns the API it was given.</summary>
    private static IModApi ApplyKeeper(ApplyHarness h)
    {
        IModApi? api = null;
        PipelineResult result = h.Apply(h.Add(Keeper, given => api = given));
        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
        return api!;
    }

    private static string NameOf(Member member)
        => member == Member.RegisterSystemByFactory ? nameof(IModApi.RegisterSystem) : member.ToString();

    private static void Use(IModApi api, Member member)
    {
        switch (member)
        {
            case Member.RegisterComponent: api.RegisterComponent<LateState>(); break;
            case Member.RegisterManagedComponent: api.RegisterManagedComponent<LateManagedState>(); break;
            case Member.RegisterSystem: api.RegisterSystem<LateSystem>(); break;
            case Member.RegisterSystemByFactory: api.RegisterSystem(_ => new LateSystem()); break;
            case Member.RegisterWorldSeeder: api.RegisterWorldSeeder(_ => { }); break;
            case Member.Subscribe: api.Subscribe<Signal>(_ => { }); break;
            case Member.Publish: api.Publish(new Signal()); break;
            case Member.PublishContract: api.PublishContract(new LateContract()); break;
            default: throw new ArgumentOutOfRangeException(nameof(member));
        }
    }

    public sealed record Signal : IEvent;

    public sealed record LateContract : IModContract;

    public struct LateState : IComponent { public int Value; }

    [ManagedStorage]
    public sealed class LateManagedState : IComponent { }

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.REALTIME)]
    public sealed class LateSystem : ISimulationSystem
    {
        public static int Ticks;
        public void Initialize(ISystemContext context) { }
        public void Tick(ISystemContext context) => Ticks++;
        public void OnDispose() { }
    }

    [Fact]
    public void ASystemThatIsDisposedByTheUnload_AddsNothing()
    {
        using var h = new ApplyHarness();
        SubscribesOnDispose.Handled = 0;
        h.Apply(h.Add(Keeper, api =>
        {
            SubscribesOnDispose.Api = api;
            api.RegisterSystem<SubscribesOnDispose>();
        })).Success.Should().BeTrue();

        h.Pipeline.UnloadMod(Keeper);
        h.Services.Pawns.Publish(new LateSignal());

        SubscribesOnDispose.Handled.Should().Be(0);
    }

    [Fact]
    public void AModWhoseInitializeThrew_RegistersNothingMore()
    {
        using var h = new ApplyHarness();
        IModApi? failed = null;
        Exception? late = null;

        h.Apply(
            h.Add(Keeper, api =>
            {
                failed = api;
                throw new InvalidOperationException("deliberate failure");
            }),
            h.Add(Bystander, _ => late = Record.Exception(() => failed!.RegisterComponent<LateComponent>())));

        late.Should().BeOfType<InvalidOperationException>();
    }

    [Fact]
    public void AContextThatOutlivedItsMod_DoesNotReachTheNextLoad()
    {
        using var h = new ApplyHarness();
        int handled = 0;
        h.Apply(h.Add(Keeper, api => api.RegisterSystem<KeepsItsContext>())).Success.Should().BeTrue();
        ISystemContext old = KeepsItsContext.Context!;
        h.Pipeline.UnloadMod(Keeper);
        h.Apply(h.Add(Keeper, _ => { })).Success.Should().BeTrue();

        Action late = () => old.Subscribe<LateSignal>(_ => handled++);

        late.Should().Throw<InvalidOperationException>();
        h.Services.Pawns.Publish(new LateSignal());
        handled.Should().Be(0);
    }

    public sealed record LateSignal : IEvent;

    public struct LateComponent : IComponent
    {
        public int Value;
    }

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.REALTIME)]
    public sealed class SubscribesOnDispose : ISimulationSystem
    {
        public static IModApi? Api;
        public static int Handled;

        public void Initialize(ISystemContext context) { }
        public void Tick(ISystemContext context) { }
        public void OnDispose() => Record.Exception(() => Api!.Subscribe<LateSignal>(_ => Handled++));
    }

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.REALTIME)]
    public sealed class KeepsItsContext : ISimulationSystem
    {
        public static ISystemContext? Context;

        public void Initialize(ISystemContext context) => Context = context;
        public void Tick(ISystemContext context) { }
        public void OnDispose() { }
    }
}
