using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using DualFrontier.Application.Modding;
using DualFrontier.Core.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Bus;
using DualFrontier.Modding.Tests.Pipeline;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Sharing;

/// <summary>
/// Acceptance tests for MOD_OS_ARCHITECTURE §11.1 M4: a shared mod's record
/// is loaded into the shared ALC, regular mods that depend on it see the
/// same <see cref="Type"/> instance, and an event published from one regular
/// mod is received by a handler subscribed in another regular mod.
/// </summary>
public sealed class CrossAlcTypeIdentityTests
{
    private const string SharedEventTypeFqn = "Fixture.SharedEvents.SharedTestEvent";

    [Fact]
    public void SharedMod_DefiningEvent_LoadsIntoSharedAlc()
    {
        var loader = new ModLoader();
        var sharedAlc = new SharedModLoadContext();

        LoadedSharedMod loaded = loader.LoadSharedMod(TestModPaths.SharedEvents, sharedAlc);

        loaded.ModId.Should().Be("tests.shared.events");
        loaded.Manifest.Kind.Should().Be(ModKind.Shared);
        loaded.Context.Should().BeSameAs(sharedAlc);
        Type? sharedEventType = loaded.ExportedTypes
            .FirstOrDefault(t => t.FullName == SharedEventTypeFqn);
        sharedEventType.Should().NotBeNull(
            "the shared mod must export the SharedTestEvent record");
    }

    /// <summary>
    /// What the shared context holds stays as long as the session, although no mod refers to it any more, and
    /// it is gone once the session has ended (MOD_OS_ARCHITECTURE section 5.2, the shared ALC).
    /// </summary>
    [Fact]
    public void TheSharedContext_LivesAsLongAsTheSession_AndIsGoneAfterIt()
    {
        using var engine = new ApplyHarness();
        (WeakReference shared, WeakReference regular) = LoadBoth(engine);
        GC.Collect();
        shared.IsAlive.Should().BeTrue();

        engine.Pipeline.UnloadAll().Should().BeEmpty();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        shared.IsAlive.Should().BeTrue("an unload of all mods does not take the shared ones out");
        TypesOfTheShared(engine).Should().Contain(SharedEventTypeFqn);

        var warnings = new List<ValidationWarning>();
        engine.Pipeline.ReleaseShared(warnings);

        warnings.Should().BeEmpty();
        engine.Pipeline.GetSharedMods().Should().BeEmpty();
        ModUnloadAssertions.AssertAlcReleasedWithin(regular, context: "the regular mod");
        ModUnloadAssertions.AssertAlcReleasedWithin(shared, context: "the shared mod");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Shared, WeakReference Regular) LoadBoth(ApplyHarness engine)
    {
        PipelineResult result = engine.Apply(TestModPaths.SharedEvents, TestModPaths.SubscriberMod);
        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
        LoadedMod regular = engine.Loader.TryGetLoaded(result.LoadedModIds.Single())!;

        // Not the context, which is a field of the pipeline: what counts is that the code goes.
        return (new WeakReference(engine.Loader.TryGetLoadedShared("tests.shared.events")!.Assembly),
            new WeakReference(regular.Context));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<string?> TypesOfTheShared(ApplyHarness engine)
        => engine.Loader.TryGetLoadedShared("tests.shared.events")!.ExportedTypes.Select(type => type.FullName).ToList();

    [Fact]
    public void RegularMod_DependingOnShared_ResolvesToSameTypeInstance()
    {
        var loader = new ModLoader();
        var sharedAlc = new SharedModLoadContext();

        LoadedSharedMod shared = loader.LoadSharedMod(TestModPaths.SharedEvents, sharedAlc);
        LoadedMod publisher = loader.LoadRegularMod(TestModPaths.PublisherMod, sharedAlc);
        LoadedMod subscriber = loader.LoadRegularMod(TestModPaths.SubscriberMod, sharedAlc);

        Type sharedEventType = shared.ExportedTypes
            .Single(t => t.FullName == SharedEventTypeFqn);

        Type publisherSawType = ReadSharedEventTypeProperty(publisher.Instance);
        Type subscriberSawType = ReadSharedEventTypeProperty(subscriber.Instance);

        publisherSawType.Should().BeSameAs(sharedEventType,
            "publisher's typeof(SharedTestEvent) must resolve through the shared ALC");
        subscriberSawType.Should().BeSameAs(sharedEventType,
            "subscriber's typeof(SharedTestEvent) must resolve through the shared ALC");
    }

    [Fact]
    public void CrossAlcPubSub_DeliversEvent()
    {
        var loader = new ModLoader();
        var sharedAlc = new SharedModLoadContext();
        var registry = new ModRegistry();
        var contractStore = new ModContractStore();
        var services = new GameServices();
        KernelCapabilityRegistry capabilities = new KernelCapabilityRegistry();

        // Pass 1 — shared mod first so subsequent regular contexts can
        // delegate to its ALC.
        _ = loader.LoadSharedMod(TestModPaths.SharedEvents, sharedAlc);

        // Pass 2 — regular mods. Order matters for this test: subscriber
        // must subscribe before publisher publishes, since SharedTestEvent
        // uses synchronous delivery.
        LoadedMod subscriber = loader.LoadRegularMod(TestModPaths.SubscriberMod, sharedAlc);
        LoadedMod publisher = loader.LoadRegularMod(TestModPaths.PublisherMod, sharedAlc);

        var subApi = new RestrictedModApi(
            subscriber.ModId, subscriber.Manifest, registry, contractStore, services, capabilities);
        subscriber.Instance.Initialize(subApi);

        var pubApi = new RestrictedModApi(
            publisher.ModId, publisher.Manifest, registry, contractStore, services, capabilities);
        publisher.Instance.Initialize(pubApi);

        InvokePublic(publisher.Instance, "TriggerPublish", new object[] { "hello-cross-alc" });

        IReadOnlyList<string> received = ReadReceivedPayloads(subscriber.Instance);
        received.Should().ContainSingle()
            .Which.Should().Be("hello-cross-alc",
                "the subscriber's handler runs when the publisher publishes — " +
                "this is the M4 central acceptance demonstration of cross-ALC " +
                "type identity (MOD_OS_ARCHITECTURE §11.1)");
    }

    private static Type ReadSharedEventTypeProperty(IMod modInstance)
    {
        PropertyInfo prop = modInstance.GetType()
            .GetProperty("SharedEventType", BindingFlags.Instance | BindingFlags.Public)
            ?? throw new InvalidOperationException(
                $"Mod fixture '{modInstance.GetType().FullName}' does not expose SharedEventType.");
        object? value = prop.GetValue(modInstance);
        return value as Type
            ?? throw new InvalidOperationException("SharedEventType returned a non-Type value.");
    }

    private static IReadOnlyList<string> ReadReceivedPayloads(IMod modInstance)
    {
        PropertyInfo prop = modInstance.GetType()
            .GetProperty("ReceivedPayloads", BindingFlags.Instance | BindingFlags.Public)
            ?? throw new InvalidOperationException(
                $"Mod fixture '{modInstance.GetType().FullName}' does not expose ReceivedPayloads.");
        return prop.GetValue(modInstance) as IReadOnlyList<string>
            ?? throw new InvalidOperationException("ReceivedPayloads returned null or wrong type.");
    }

    private static void InvokePublic(IMod modInstance, string methodName, object?[] args)
    {
        MethodInfo method = modInstance.GetType()
            .GetMethod(methodName, BindingFlags.Instance | BindingFlags.Public)
            ?? throw new InvalidOperationException(
                $"Mod fixture '{modInstance.GetType().FullName}' has no method '{methodName}'.");
        method.Invoke(modInstance, args);
    }
}
