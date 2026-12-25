using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Bus;
using DualFrontier.Contracts.Core;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Interop.Marshalling;
using DualFrontier.Core.Modding;
using DualFrontier.Modding.Tests.Pipeline;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Weather;

/// <summary>
/// The weather pair, from its deployed files through a whole pipeline: a shared mod that vends an event, and a regular
/// one that publishes it, hears it and paints. A double in place of any of the parts could agree with a design that
/// does not work.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class WeatherWaveGateTests
{
    private const string SharedId = "dualfrontier.weather.contracts";
    private const string RegularId = "dualfrontier.weather";
    private const string EventFqn = "DualFrontier.Mod.Weather.Contracts.WeatherChangedEvent";
    private const string ComponentFqn = "DualFrontier.Mod.Weather.WeatherStateComponent";

    private static string PublishToken => "mod." + SharedId + ".publish:" + EventFqn;
    private static string SubscribeToken => "mod." + SharedId + ".subscribe:" + EventFqn;

    // Longer than the time between two transitions of the weather, rounded up to the rate of the system.
    private const int TicksPastFirstTransition = 340;

    /// <summary>
    /// The event is of a mod and not of the engine: a shared mod vends it, a regular mod publishes it through the
    /// strict capability gate, a system hears it, and something can be seen. Only the renderer is a double.
    /// </summary>
    [Fact]
    public void F55_WeatherPair_LoadsTicksTransitionsAndRoundTripsItsOwnEventCrossOwner()
    {
        using var h = new WeatherHarness();

        PipelineResult result = h.ApplyWeatherPair();
        result.Success.Should().BeTrue(
            "the pair must load through the real pipeline; errors: " + WeatherHarness.Describe(result));
        result.LoadedModIds.Should().Contain(RegularId);

        h.World.EntityCount.Should().Be(0, "nothing exists before the mechanic runs");

        h.Tick(TicksPastFirstTransition);

        h.World.EntityCount.Should().Be(1,
            "the mechanic mints exactly ONE weather singleton and adopts it on every later tick");
        h.Sink.Calls.Should().NotBeEmpty(
            "a transition publishes WeatherChangedEvent across the owner boundary, the sibling system " +
            "receives it through the gate, and paints. If any link were broken this list would be empty.");
    }

    [Fact]
    public void WeatherHistory_IsDeterministic_AcrossTwoIndependentSessions()
    {
        List<(float R, float G, float B, float Strength)> Run()
        {
            using var h = new WeatherHarness();
            h.ApplyWeatherPair().Success.Should().BeTrue();
            h.Tick(TicksPastFirstTransition * 3);
            return h.Sink.Calls;
        }

        List<(float R, float G, float B, float Strength)> first = Run();
        List<(float R, float G, float B, float Strength)> second = Run();

        first.Should().NotBeEmpty("the run must actually produce transitions for this to mean anything");
        second.Should().Equal(first,
            "the transition law is a pure hash of (SimTick, current kind) over a compile-time seed: " +
            "no wall clock and no RNG state, so identical tick histories give identical weather histories");
    }

    [Fact]
    public void EveryTint_StaysInRange_AndClearRestoresTheUntintedScene()
    {
        using var h = new WeatherHarness();
        h.ApplyWeatherPair().Success.Should().BeTrue();

        h.Tick(TicksPastFirstTransition * 4);

        h.Sink.Calls.Should().NotBeEmpty();
        foreach ((float r, float g, float b, float strength) in h.Sink.Calls)
        {
            r.Should().BeInRange(0f, 1f);
            g.Should().BeInRange(0f, 1f);
            b.Should().BeInRange(0f, 1f);
            strength.Should().BeInRange(0f, 1f);

            // Clear is the only kind whose table colour is pure white, and it is also the only
            // kind the mod gives intensity 0, so its strength must be exactly 0.
            bool isClear = r == 1f && g == 1f && b == 1f;
            if (isClear)
                strength.Should().Be(0f, "Clear must restore the untinted scene exactly, not approximately");
            else
                strength.Should().BeGreaterThan(0f, "non-Clear weather must be visible");
        }
    }

    [Fact]
    public void Unload_RemovesTheMechanicEntirely_AndLeavesTheEngineHealthy()
    {
        using var h = new WeatherHarness();
        h.ApplyWeatherPair().Success.Should().BeTrue();
        h.Tick(TicksPastFirstTransition);
        h.Sink.Calls.Should().NotBeEmpty("precondition: the mechanic was running");

        h.Pipeline.UnloadMod(RegularId);
        int callsAtUnload = h.Sink.Calls.Count;

        h.Tick(TicksPastFirstTransition * 2);

        h.Sink.Calls.Count.Should().Be(callsAtUnload,
            "the systems left the graph and unload chain step 1 released the subscription, so no " +
            "further weather is simulated OR delivered");

        // OnDispose gets no context, and nothing takes the entities of a mod back: a later load goes on with them.
        h.World.EntityCount.Should().Be(1,
            "the entity outlives the load context that created it");

        Action keepTicking = () => h.Tick(50);
        keepTicking.Should().NotThrow("an unloaded mod must leave the engine healthy, not merely quiet");
    }

    [Fact]
    public void Unload_ClearsTheAmbientTint_SoTheSceneDoesNotStayPainted()
    {
        // The end of the subscription only stops later tints, and a mod that leaves during a storm would leave the
        // scene dark with nothing left to explain it.
        using var h = new WeatherHarness();
        h.ApplyWeatherPair().Success.Should().BeTrue();
        h.Tick(TicksPastFirstTransition);

        h.Sink.Calls.Should().NotBeEmpty("precondition: the mechanic painted something");

        h.Pipeline.UnloadMod(RegularId);

        (float R, float G, float B, float Strength) last = h.Sink.Calls[^1];
        last.Strength.Should().Be(0f,
            "the LAST thing an unloading weather mod does is un-paint: strength 0 is the identity " +
            "modulation, so the scene returns to exactly its untinted state");
        last.R.Should().Be(1f);
        last.G.Should().Be(1f);
        last.B.Should().Be(1f);
    }

    /// <summary>
    /// A new version that is refused after its start is disposed while the earlier one runs on. What it takes back must
    /// be what it has given, or the storm goes on without its colour until the weather changes.
    /// </summary>
    [Fact]
    public void ARefusedReloadOfWeather_LeavesTheTintOfTheStorm()
    {
        using var h = new ApplyHarness();
        TickUntilTheWeatherShows(h);
        int painted = h.Sink.Calls.Count;
        string breaking = h.Add("tests.weather.breaking", api => api.RegisterWorldSeeder(
            _ => throw new InvalidOperationException("deliberate seeder failure")));

        PipelineResult result = h.Exchange([WeatherHarness.WeatherPath, breaking], RegularId);

        result.Success.Should().BeFalse();
        result.Warnings.Should().BeEmpty();
        h.Sink.Calls.Should().HaveCount(painted, "the refused version has painted nothing and takes nothing back");
        for (int i = 0; i < TicksPastFirstTransition; i++)
            h.Tick();
        h.Sink.Calls.Should().HaveCountGreaterThan(painted, "the weather goes on");
        h.World.EntityCount.Should().Be(1);
    }

    /// <summary>
    /// The earlier version takes its colour off when it is released, and the weather goes on. So the new one paints
    /// what it finds. It is no change of the weather, and nobody may hear of one.
    /// </summary>
    [Fact]
    public void AnAcceptedReloadOfWeather_KeepsTheTintOfTheStorm_AfterOneTick()
    {
        using var h = new ApplyHarness();
        TickUntilTheWeatherShows(h);
        (float R, float G, float B, float Strength) storm = h.Sink.Calls[^1];
        int painted = h.Sink.Calls.Count;
        int changes = 0;
        ListenToTheWeather(h, () => changes++);

        h.Exchange([WeatherHarness.WeatherPath], RegularId).Success.Should().BeTrue();
        h.Tick();

        h.Sink.Calls[^1].Should().Be(storm);
        for (int i = 0; i < 20; i++)
            h.Tick();
        h.Sink.Calls.Should().HaveCount(painted + 2, "the one that left has cleared it, and the new one paints it once");
        changes.Should().Be(0);
        while (changes == 0 && h.Ticks.CurrentTick < TicksPastFirstTransition * 20)
            h.Tick();
        changes.Should().Be(1, "a listener that hears nothing would prove nothing");
    }

    [Fact]
    public void AFirstStart_InClearWeather_PaintsNothing()
    {
        using var h = new WeatherHarness();
        h.ApplyWeatherPair().Success.Should().BeTrue();

        h.Tick(200);

        h.World.EntityCount.Should().Be(1, "the weather is there, and it is clear");
        h.Sink.Calls.Should().BeEmpty();
    }

    /// <summary>
    /// The identity of a component is its owner and its name and not the <see cref="Type"/> object (K-L4), so the type of
    /// a new load context gets the id and the store of the one before it, and the weather goes on where it was.
    /// </summary>
    [Fact]
    public void Reload_AdoptsTheSurvivingSingleton_ComponentIdentitySurvivesAlcReload()
    {
        using var h = new WeatherHarness();
        h.ApplyWeatherPair().Success.Should().BeTrue();
        h.Tick(TicksPastFirstTransition);
        h.Pipeline.UnloadMod(RegularId);
        h.World.EntityCount.Should().Be(1);

        // The pair, as a player who puts the mod in again does it: the shared mod is still there and is used again.
        PipelineResult again = h.ApplyWeatherPair();
        again.Success.Should().BeTrue(
            "a shared mod that is resident is used again; errors: " + WeatherHarness.Describe(again));

        int before = h.Sink.Calls.Count;
        h.Tick(TicksPastFirstTransition);

        h.World.EntityCount.Should().Be(1,
            "the reloaded ALC's component Type re-adopts the surviving identity, so its id is the " +
            "same id, the singleton span reads the survivor, and no second weather entity is minted");
        h.Sink.Calls.Count.Should().BeGreaterThan(before,
            "the reloaded mechanic runs -- and it runs against the survivor, so weather RESUMES");
    }

    /// <summary>
    /// Nothing on the way of a tick may keep a type of a mod beyond its unload. A cache with the type of a system for
    /// its key would: the type holds the load context.
    /// </summary>
    [Fact]
    public void Unload_AfterTicking_ReleasesTheModAlc_TickPathHoldsNoTypeKey()
    {
        using var h = new WeatherHarness();
        h.ApplyWeatherPair().Success.Should().BeTrue();
        h.Tick(TicksPastFirstTransition);

        IReadOnlyList<ValidationWarning> warnings = h.Pipeline.UnloadMod(RegularId);

        warnings.Should().BeEmpty(
            "nothing on the way of a tick holds a type, so the wait for the memory ends at once and " +
            "advises no restart");
    }

    /// <summary>
    /// A cache that is filled at the first use is full after one tick, so this is the cheapest case that sees one. After
    /// many ticks a queue that grows could be the cause as well.
    /// </summary>
    [Fact]
    public void Unload_AfterSingleTick_ReleasesTheModAlc_Immediately()
    {
        using var h = new WeatherHarness();
        h.ApplyWeatherPair().Success.Should().BeTrue();
        h.Tick(1);

        IReadOnlyList<ValidationWarning> warnings = h.Pipeline.UnloadMod(RegularId);

        warnings.Should().BeEmpty(
            "the rate of a system is read when it is loaded, so its first tick has nothing to keep");
    }

    /// <summary>
    /// The control of the two above: the mod is initialized and has claimed its component, and nothing has ticked. When
    /// this one fails as well, it is the load that keeps the context, and not the tick.
    /// </summary>
    [Fact]
    public void Unload_WithoutTicking_ReleasesTheModAlc_Immediately()
    {
        using var h = new WeatherHarness();
        h.ApplyWeatherPair().Success.Should().BeTrue();

        IReadOnlyList<ValidationWarning> warnings = h.Pipeline.UnloadMod(RegularId);

        warnings.Should().BeEmpty(
            "a load alone keeps nothing of the mod");
    }

    /// <summary>
    /// The component belongs to the mod and not to the kernel (K-L4). Two mods may name a component alike, and under
    /// one owner they would share an id and a store. Only the pipeline knows the owner, so it allocates the id.
    /// </summary>
    [Fact]
    public void ModComponent_TakesAnOwnerScopedId_AtApply_NotAKernelOne()
    {
        using var h = new WeatherHarness();
        h.ApplyWeatherPair().Success.Should().BeTrue();

        ComponentTypeRegistry registry = h.World.Registry!;
        registry.TryGetCachedId(ResolveWeatherComponentType(h), out uint id).Should().BeTrue(
            "the pipeline allocates the id at Apply, before any tick runs");

        ComponentIdentity identity = registry.Lookup(id)!.Value;
        identity.Owner.Should().Be("mod." + RegularId,
            "the component belongs to the mod that declared it, not to the engine");
        identity.TypeFullName.Should().Be(ComponentFqn);
    }

    /// <summary>
    /// A component of a mod that never went through <c>IModApi.RegisterComponent</c> is refused, and the message names
    /// the remedy. Taken in under the owner of the kernel, it would share its identity with one of another mod. The
    /// test loads the assembly past the pipeline, because that is the case the guard is for.
    /// </summary>
    [Fact]
    public void UnregisteredCollectibleType_Throws_NamingTheRemedy()
    {
        var probe = new AssemblyLoadContext("guard-probe", isCollectible: true);
        Assembly modAssembly = probe.LoadFromAssemblyPath(
            Path.Combine(WeatherHarness.WeatherPath, "DualFrontier.Mod.Weather.dll"));
        Type componentType = modAssembly.GetType(ComponentFqn)!;
        componentType.Should().NotBeNull();
        AssemblyLoadContext.GetLoadContext(modAssembly)!.IsCollectible.Should().BeTrue(
            "precondition: the probe context must be collectible for the guard to apply");

        using NativeWorld world = DualFrontier.Core.Interop.Bootstrap.Run(useRegistry: true);
        EntityId entity = world.CreateEntity();
        MethodInfo add = typeof(NativeWorld)
            .GetMethod(nameof(NativeWorld.AddComponent))!
            .MakeGenericMethod(componentType);

        Action act = () => add.Invoke(world, new[] { (object)entity, Activator.CreateInstance(componentType)! });

        act.Should().Throw<TargetInvocationException>()
            .WithInnerException<InvalidOperationException>()
            .WithMessage("*IModApi.RegisterComponent*",
                "the diagnostic must hand the mod author the fix, not just report a refusal");
    }

    /// <summary>
    /// The same for a context that does not unload, as the one of the shared mods is: it holds types of mods too, so a
    /// guard that asked whether the context is collectible would let them into the namespace of the kernel.
    /// </summary>
    [Fact]
    public void UnregisteredNonCollectibleModType_IsAlsoRefused_NotAdoptedByTheKernel()
    {
        var sharedLike = new AssemblyLoadContext("shared-like-probe", isCollectible: false);
        Assembly modAssembly = sharedLike.LoadFromAssemblyPath(
            Path.Combine(WeatherHarness.WeatherPath, "DualFrontier.Mod.Weather.dll"));
        Type componentType = modAssembly.GetType(ComponentFqn)!;

        AssemblyLoadContext probeContext = AssemblyLoadContext.GetLoadContext(modAssembly)!;
        probeContext.IsCollectible.Should().BeFalse(
            "precondition: this probe stands in for the shared-mod ALC, which is non-collectible");
        probeContext.Should().NotBeSameAs(AssemblyLoadContext.Default,
            "precondition: it is still not the kernel's own context");

        using NativeWorld world = DualFrontier.Core.Interop.Bootstrap.Run(useRegistry: true);
        EntityId entity = world.CreateEntity();
        MethodInfo add = typeof(NativeWorld)
            .GetMethod(nameof(NativeWorld.AddComponent))!
            .MakeGenericMethod(componentType);

        Action act = () => add.Invoke(world, new[] { (object)entity, Activator.CreateInstance(componentType)! });

        act.Should().Throw<TargetInvocationException>()
            .WithInnerException<InvalidOperationException>()
            .WithMessage("*IModApi.RegisterComponent*",
                "a mod type must be refused whether or not its context happens to be collectible");
    }

    private static void TickUntilTheWeatherShows(ApplyHarness h)
    {
        h.Apply(WeatherHarness.ContractsPath, WeatherHarness.WeatherPath).Success.Should().BeTrue();
        while (h.Sink.Calls.Count == 0 || h.Sink.Calls[^1].Strength == 0f)
        {
            h.Ticks.CurrentTick.Should().BeLessThan(TicksPastFirstTransition * 20, "a weather that shows has to come");
            h.Tick();
        }
    }

    // The event is of a mod, so the test cannot name its type.
    private static void ListenToTheWeather(ApplyHarness h, Action onChange)
        => typeof(WeatherWaveGateTests)
            .GetMethod(nameof(Listen), BindingFlags.Static | BindingFlags.NonPublic)!
            .MakeGenericMethod(h.Loader.TryGetLoadedShared(SharedId)!.Assembly.GetType(EventFqn)!)
            .Invoke(null, [h.Services.Pawns, onChange]);

    private static void Listen<TEvent>(IEventBus bus, Action onChange) where TEvent : IEvent
        => bus.Subscribe<TEvent>(_ => onChange());

    /// <summary>The component type of the loaded mod, which lives in the load context of that mod alone.</summary>
    private static Type ResolveWeatherComponentType(WeatherHarness h)
    {
        foreach (ActiveModInfo info in h.Pipeline.GetActiveMods())
        {
            if (info.ModId != RegularId)
                continue;

            foreach (Type claimed in h.Registry.ComponentTypesOf(RegularId))
            {
                if (claimed.FullName == ComponentFqn)
                    return claimed;
            }
        }

        throw new InvalidOperationException(
            $"The loaded weather mod did not claim {ComponentFqn}; the harness precondition is broken.");
    }

    [Fact]
    public void OwnershipLifecycle_SharedPersistsAcrossRegularUnload()
    {
        using var h = new WeatherHarness();
        h.ApplyWeatherPair().Success.Should().BeTrue();

        KernelCapabilityRegistry ledger = h.Ledger;
        ledger.Provides(PublishToken).Should().BeTrue("the shared mod owns the event type");
        ledger.Provides(SubscribeToken).Should().BeTrue();
        ledger.OwnerOf(EventFqn).Should().Be("mod." + SharedId);
        ledger.Owns("mod." + RegularId, ComponentFqn).Should().BeFalse(
            "the component carries no [ModAccessible], so it emits no capability token at all");

        h.Pipeline.UnloadMod(RegularId);

        ledger.Provides(PublishToken).Should().BeTrue(
            "SHARED ownership persists for the session: the assembly is still resolvable in the " +
            "non-collectible shared ALC, so revoking its ownership would make the ledger lie");
        ledger.OwnerOf(EventFqn).Should().Be("mod." + SharedId);
    }

    [Fact]
    public void ValidationFailureRollback_LeavesNoPhantomRegularOwnership()
    {
        using var h = new WeatherHarness();

        // Without the shared mod it depends on, so the batch is refused.
        PipelineResult result = h.Pipeline.Apply(new[] { WeatherHarness.WeatherPath });

        result.Success.Should().BeFalse("the declared shared dependency is absent from the batch");
        h.Ledger.Capabilities
            .Where(c => c.StartsWith("mod." + RegularId + ".", StringComparison.Ordinal))
            .Should().BeEmpty(
                "a rolled-back mod must leave NO ownership behind, or a later mod could silently " +
                "satisfy a capability token against a phantom provider");
    }
}
