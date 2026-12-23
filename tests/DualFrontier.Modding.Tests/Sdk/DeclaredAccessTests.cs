using System;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Modding;
using DualFrontier.Contracts.Sdk;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;
using DualFrontier.Modding.Tests.Pipeline;
using Xunit;

namespace DualFrontier.Modding.Tests.Sdk;

/// <summary>
/// A system of a mod touches the components its <see cref="SystemAccessAttribute"/> declares and no others
/// (MOD_OS_ARCHITECTURE section 10.1, the mechanisms). The scheduler runs systems side by side on the
/// word of that attribute.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class DeclaredAccessTests
{
    private const string Mod = "tests.declared";

    public struct Read : IComponent { public int Value; }

    public struct Written : IComponent { public int Value; }

    public struct Forgotten : IComponent { public int Value; }

    public sealed record Nudge : IEvent;

    /// <summary>What the system does in a tick and on an event; set by the test.</summary>
    private static Action<ISystemContext>? s_tick;
    private static Action<ISystemContext>? s_onNudge;
    private static int s_ticks;

    [SystemAccess(reads: new[] { typeof(Read) }, writes: new[] { typeof(Written) })]
    [TickRate(TickRates.REALTIME)]
    private sealed class Declaring : ISimulationSystem
    {
        public void Initialize(ISystemContext context) => context.Subscribe<Nudge>(_ => s_onNudge?.Invoke(context));

        public void Tick(ISystemContext context)
        {
            s_ticks++;
            s_tick?.Invoke(context);
        }

        public void OnDispose() { }
    }

    public static TheoryData<string> Reads => new() { "TryGet", "Has", "Get", "Span" };

    [Theory]
    [MemberData(nameof(Reads))]
    public void ADeclaredRead_AndAReadOfWhatIsWritten_AreGranted(string form)
        => InWorld((view, entity) =>
        {
            Touch<Read>(view, entity, form);
            Touch<Written>(view, entity, form);
        });

    [Theory]
    [MemberData(nameof(Reads))]
    public void AnUndeclaredRead_IsRefused_AndTheTextSaysWhatToAdd(string form)
        => InWorld((view, entity) =>
        {
            Action read = () => Touch<Forgotten>(view, entity, form);

            read.Should().Throw<CapabilityViolationException>().Which.Message.Should().Be(
                $"System '{typeof(Declaring).FullName}' of mod '{Mod}' reads '{typeof(Forgotten).FullName}', and its " +
                "[SystemAccess] does not declare that. Add the component to 'reads'.");
        });

    [Fact]
    public void ABatch_NeedsTheComponentInWrites()
        => InWorld((view, entity) =>
        {
            using (WriteScope<Written> batch = view.BeginBatch<Written>())
                batch.Update(entity, new Written { Value = 5 });
            view.GetComponent<Written>(entity).Value.Should().Be(5);

            Action write = () => view.BeginBatch<Read>().Dispose();

            write.Should().Throw<CapabilityViolationException>().WithMessage($"*writes '{typeof(Read).FullName}'*'writes'.");
        });

    /// <summary>A seeder runs alone before the first tick, so nothing can race with it.</summary>
    [Fact]
    public void AViewWithoutASystem_IsNotHeldToADeclaration()
        => InWorld(
            (view, entity) =>
            {
                Touch<Forgotten>(view, entity, "Get");
                view.BeginBatch<Forgotten>().Dispose();
            },
            system: null);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AViolation_IsAContainedFaultOfTheMod(bool inAHandler)
    {
        using var h = new ApplyHarness();
        s_ticks = 0;
        Action<ISystemContext> violate = context => context.HasComponent<Forgotten>(default);
        s_onNudge = violate;
        s_tick = inAHandler ? context => context.Publish(new Nudge()) : violate;
        h.Apply(h.Add(Mod, api => api.RegisterSystem<Declaring>())).Success.Should().BeTrue();

        h.Tick();
        h.Tick();

        s_ticks.Should().Be(1, "a mod at fault is skipped");
        h.Faults.GetFault(Mod)!.ToString().Should()
            .Contain(nameof(CapabilityViolationException)).And.Contain(typeof(Forgotten).FullName);
    }

    [Fact]
    public void TheContextOfASeeder_EndsWithTheSeeding()
    {
        using var h = new ApplyHarness();
        ISystemContext? kept = null;
        s_onNudge = null;
        s_tick = _ => kept!.HasComponent<Forgotten>(default);
        h.Apply(h.Add(Mod, api =>
        {
            api.RegisterSystem<Declaring>();
            api.RegisterWorldSeeder(context =>
            {
                context.HasComponent<Forgotten>(default);
                kept = context;
            });
        })).Success.Should().BeTrue();

        h.Tick();

        h.Faults.GetFault(Mod)!.ToString().Should().Contain("ends with the seeding");
    }

    [Fact]
    public void TheCheck_AllocatesNothing()
        => InWorld((view, entity) =>
        {
            view.HasComponent<Read>(entity);
            long before = GC.GetAllocatedBytesForCurrentThread();

            for (int i = 0; i < 1000; i++)
                view.HasComponent<Read>(entity);

            (GC.GetAllocatedBytesForCurrentThread() - before).Should().Be(0);
        });

    private static void Touch<T>(ISystemContext view, EntityId entity, string form) where T : unmanaged, IComponent
    {
        switch (form)
        {
            case "TryGet": view.TryGetComponent(entity, out T _).Should().BeTrue(); break;
            case "Has": view.HasComponent<T>(entity).Should().BeTrue(); break;
            case "Get": view.GetComponent<T>(entity); break;
            default: view.AcquireSpan<T>().Dispose(); break;
        }
    }

    private static void InWorld(Action<ISystemContext, EntityId> act)
        => InWorld(act, typeof(Declaring));

    private static void InWorld(Action<ISystemContext, EntityId> act, Type? system)
    {
        using var world = new NativeWorld();
        EntityId entity = world.CreateEntity();
        world.AddComponent(entity, new Read());
        world.AddComponent(entity, new Written());
        world.AddComponent(entity, new Forgotten());
        var view = new SystemContextView(new ModRegistry(), Mod, () => 0L, system);

        SystemExecutionContext.PushContext(
            new SystemExecutionContext("T", SystemOrigin.Mod, Mod, new NullModFaultSink(), world));
        try
        {
            act(view, entity);
        }
        finally
        {
            SystemExecutionContext.PopContext();
        }
    }
}
