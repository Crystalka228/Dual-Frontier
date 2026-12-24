using System;
using System.Collections.Generic;
using System.IO;
using DualFrontier.Application.Modding;
using DualFrontier.Core.Modding;
using DualFrontier.Contracts.Bus;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Bus;
using DualFrontier.Core.Diagnostics;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Api;

public sealed record TestCombatEvent(int Value) : IEvent;

public sealed class RestrictedModApiV2Tests
{
    private const string TestModId = "test.mod";

    [Fact]
    public void CapabilityViolationException_MessageCtor_PreservesMessage()
    {
        var ex = new CapabilityViolationException("custom msg");
        ex.Message.Should().Be("custom msg");
    }

    [Fact]
    public void Publish_NullEvent_ThrowsArgumentNullException()
    {
        var (api, _) = BuildApi(ManifestCapabilities.Empty);
        Action act = () => api.Publish<TestCombatEvent>(null!);
        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Publish_V2ManifestWithCapability_DoesNotThrow()
    {
        var (api, _) = BuildApi(V2CapsPublishOnly());
        Action act = () => api.Publish(new TestCombatEvent(1));
        act.Should().NotThrow();
    }

    [Fact]
    public void Publish_V2ManifestWithoutCapability_ThrowsCapabilityViolation()
    {
        var (api, _) = BuildApi(V2CapsSubscribeOnly());
        Action act = () => api.Publish(new TestCombatEvent(1));
        act.Should().Throw<CapabilityViolationException>()
            .Which.Message.Should().Contain("kernel.publish:");
    }

    [Fact]
    public void Publish_ManifestWithNoCapabilities_LogsWarningAndProceeds()
    {
        var output = new StringWriter();
        var log = new EngineLog(() => output, () => TextWriter.Null);
        var (api, _) = BuildApi(ManifestCapabilities.Empty, log);

        Action act = () => api.Publish(new TestCombatEvent(1));

        act.Should().NotThrow();
        log.FlushBeforeTheEnd().Should().BeTrue();
        output.ToString().Should().Contain($"[WARNING][{TestModId}]")
            .And.Contain("declares no capabilities")
            .And.NotContain("v1 manifest", "the parser refuses such a manifest, so none gets here");
    }

    /// <summary>The tools and a player read these lines, on standard output.</summary>
    [Theory]
    [InlineData(ModLogLevel.Debug, "[DEBUG]")]
    [InlineData(ModLogLevel.Info, "[INFO]")]
    [InlineData(ModLogLevel.Warning, "[WARNING]")]
    [InlineData(ModLogLevel.Error, "[ERROR]")]
    public void Log_IsOneLineOnStandardOutput_WithTheLevelAndTheMod(ModLogLevel level, string begins)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var log = new EngineLog(() => output, () => error);
        var (api, _) = BuildApi(ManifestCapabilities.Empty, log);

        api.Log(level, "two\nlines");

        log.FlushBeforeTheEnd().Should().BeTrue();
        output.ToString().Should().Be($"{begins}[{TestModId}] two lines{Environment.NewLine}");
        error.ToString().Should().BeEmpty();
    }

    /// <summary>A mod logs inside a tick, and its output can be a pipe that nobody reads.</summary>
    [Fact]
    public async Task Log_ToAnOutputThatNobodyReads_ComesBack()
    {
        var never = new TaskCompletionSource();
        var log = new EngineLog(
            () =>
            {
                never.Task.Wait();
                return TextWriter.Null;
            },
            () => TextWriter.Null);
        var (api, _) = BuildApi(ManifestCapabilities.Empty, log);

        Task logging = Task.Run(() =>
        {
            for (int i = 0; i < 1000; i++)
                api.Log(ModLogLevel.Info, "still here");
        });
        Task first = await Task.WhenAny(logging, Task.Delay(TimeSpan.FromSeconds(60)));
        never.SetResult();

        first.Should().BeSameAs(logging);
    }

    [Fact]
    public void Subscribe_NullHandler_ThrowsArgumentNullException()
    {
        var (api, _) = BuildApi(ManifestCapabilities.Empty);
        Action act = () => api.Subscribe<TestCombatEvent>(null!);
        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Subscribe_V2ManifestWithCapability_TracksSubscription()
    {
        var (api, _) = BuildApi(V2CapsSubscribeOnly());
        api.Subscribe<TestCombatEvent>(_ => { });
        api.SubscriptionCount.Should().Be(1);
    }

    [Fact]
    public void Subscribe_V2ManifestWithoutCapability_ThrowsCapabilityViolation()
    {
        var (api, _) = BuildApi(V2CapsPublishOnly());
        Action act = () => api.Subscribe<TestCombatEvent>(_ => { });
        act.Should().Throw<CapabilityViolationException>()
            .Which.Message.Should().Contain("kernel.subscribe:");
    }

    [Fact]
    public void PublishSubscribe_RoundTrip_DeliversEventToHandler()
    {
        var (api, _) = BuildApi(V2Caps());
        TestCombatEvent? received = null;
        api.Subscribe<TestCombatEvent>(e => received = e);
        api.Publish(new TestCombatEvent(42));
        received.Should().NotBeNull();
        received!.Value.Should().Be(42);
    }

    [Fact]
    public void UnsubscribeAll_AfterSubscribe_HandlerNotInvokedOnPublish()
    {
        var (api, _) = BuildApi(V2Caps());
        int callCount = 0;
        api.Subscribe<TestCombatEvent>(_ => callCount++);
        api.UnsubscribeAll();
        api.Publish(new TestCombatEvent(0));
        callCount.Should().Be(0);
    }

    [Fact]
    public void UnsubscribeAll_AfterSubscribe_SubscriptionCountIsZero()
    {
        var (api, _) = BuildApi(V2Caps());
        api.Subscribe<TestCombatEvent>(_ => { });
        api.UnsubscribeAll();
        api.SubscriptionCount.Should().Be(0);
    }

    [Fact]
    public void GetOwnManifest_ReturnsConstructorManifest()
    {
        var manifest = new ModManifest { Id = TestModId };
        var api = new RestrictedModApi(
            TestModId,
            manifest,
            new ModRegistry(),
            new ModContractStore(),
            new GameServices(),
            new KernelCapabilityRegistry());
        api.GetOwnManifest().Should().BeSameAs(manifest);
    }

    [Fact]
    public void GetKernelCapabilities_ReturnsRegistryCapabilities_SameInstanceAcrossCalls()
    {
        var (api, _) = BuildApi(ManifestCapabilities.Empty);
        IReadOnlySet<string> first = api.GetKernelCapabilities();
        IReadOnlySet<string> second = api.GetKernelCapabilities();
        second.Should().BeSameAs(first);
    }

    [Fact]
    public void Log_AnyLevel_DoesNotThrow()
    {
        var (api, _) = BuildApi(ManifestCapabilities.Empty);
        TextWriter originalOut = Console.Out;
        try
        {
            Console.SetOut(new StringWriter());
            foreach (ModLogLevel level in Enum.GetValues<ModLogLevel>())
            {
                Action act = () => api.Log(level, "test");
                act.Should().NotThrow();
            }
        }
        finally
        {
            Console.SetOut(originalOut);
        }
    }

    // --- Subscribe handler wrapping --------------------------------------

    [Fact]
    public void Subscribe_with_active_context_invokes_handler_with_same_context()
    {
        var (api, _) = BuildApi(V2Caps());
        SystemExecutionContext ctx = BuildTestContext();
        SystemExecutionContext? observed = null;

        SystemExecutionContext.PushContext(ctx);
        try
        {
            api.Subscribe<TestCombatEvent>(_ =>
                observed = SystemExecutionContext.Current);
        }
        finally
        {
            SystemExecutionContext.PopContext();
        }

        api.Publish(new TestCombatEvent(1));

        observed.Should().BeSameAs(ctx);
    }

    [Fact]
    public void Subscribe_without_active_context_invokes_handler_with_null_context()
    {
        var (api, _) = BuildApi(V2Caps());
        SystemExecutionContext? observed = null;
        bool handlerRan = false;

        api.Subscribe<TestCombatEvent>(_ =>
        {
            observed = SystemExecutionContext.Current;
            handlerRan = true;
        });

        Action act = () => api.Publish(new TestCombatEvent(1));
        act.Should().NotThrow();
        handlerRan.Should().BeTrue();
        observed.Should().BeNull();
    }

    [Fact]
    public void Subscribe_handler_context_is_popped_after_handler_returns()
    {
        var (api, _) = BuildApi(V2Caps());
        SystemExecutionContext ctx = BuildTestContext();

        SystemExecutionContext.PushContext(ctx);
        try
        {
            api.Subscribe<TestCombatEvent>(_ => { });
        }
        finally
        {
            SystemExecutionContext.PopContext();
        }

        api.Publish(new TestCombatEvent(1));

        SystemExecutionContext.Current.Should().BeNull();
    }

    [Fact]
    public void Subscribe_handler_context_is_popped_when_handler_throws()
    {
        var (api, _) = BuildApi(V2Caps());
        SystemExecutionContext ctx = BuildTestContext();

        SystemExecutionContext.PushContext(ctx);
        try
        {
            api.Subscribe<TestCombatEvent>(_ =>
                throw new InvalidOperationException("test handler failure"));
        }
        finally
        {
            SystemExecutionContext.PopContext();
        }

        try { api.Publish(new TestCombatEvent(1)); }
        catch (InvalidOperationException) { /* the handler's own */ }

        SystemExecutionContext.Current.Should().BeNull();
    }

    [Fact]
    public void Publish_SelfOwnedType_IsAutoGranted_WithoutManifestDeclaration()
    {
        var ledger = new KernelCapabilityRegistry();
        ledger.RegisterOwner($"mod.{TestModId}", typeof(TestCombatEvent).Assembly);

        // Not empty, or the leniency for a manifest without capabilities would admit the event.
        var manifest = new ModManifest
        {
            Id = TestModId,
            Capabilities = ManifestCapabilities.Parse(new[] { "kernel.publish:Some.Other.Event" }, null),
        };
        var api = new RestrictedModApi(
            TestModId, manifest, new ModRegistry(), new ModContractStore(),
            new GameServices(), ledger);

        Action act = () => api.Publish(new TestCombatEvent(1));
        act.Should().NotThrow(
            "a mod is auto-granted its own registered types (self-access) without declaring them");
    }

    [Fact]
    public void Publish_NotSelfOwned_AndUndeclared_StillThrows()
    {
        var manifest = new ModManifest
        {
            Id = TestModId,
            Capabilities = ManifestCapabilities.Parse(new[] { "kernel.publish:Some.Other.Event" }, null),
        };
        var api = new RestrictedModApi(
            TestModId, manifest, new ModRegistry(), new ModContractStore(),
            new GameServices(), new KernelCapabilityRegistry());

        Action act = () => api.Publish(new TestCombatEvent(1));
        act.Should().Throw<CapabilityViolationException>(
            "cross-owner access without a declared capability is still gated");
    }

    [Fact]
    public void Publish_CrossOwnerEvent_WithOwnerNamespacedToken_IsAdmitted()
    {
        var ledger = new KernelCapabilityRegistry();
        ledger.RegisterOwner("mod.provider", typeof(TestCombatEvent).Assembly);
        string ownerToken = $"mod.provider.publish:{typeof(TestCombatEvent).FullName}";

        var manifest = new ModManifest
        {
            Id = TestModId,
            Capabilities = ManifestCapabilities.Parse(new[] { ownerToken }, null),
        };
        var api = new RestrictedModApi(
            TestModId, manifest, new ModRegistry(), new ModContractStore(),
            new GameServices(), ledger);

        Action act = () => api.Publish(new TestCombatEvent(1));
        act.Should().NotThrow(
            "the gate resolves the event's registered owner and admits the owner-namespaced token");
    }

    [Fact]
    public void Publish_CrossOwnerEvent_WithKernelTokenOnly_StillThrows()
    {
        var ledger = new KernelCapabilityRegistry();
        ledger.RegisterOwner("mod.provider", typeof(TestCombatEvent).Assembly);

        var manifest = new ModManifest
        {
            Id = TestModId,
            Capabilities = ManifestCapabilities.Parse(
                new[] { $"kernel.publish:{typeof(TestCombatEvent).FullName}" }, null),
        };
        var api = new RestrictedModApi(
            TestModId, manifest, new ModRegistry(), new ModContractStore(),
            new GameServices(), ledger);

        Action act = () => api.Publish(new TestCombatEvent(1));
        act.Should().Throw<CapabilityViolationException>(
            "a mod-owned event is gated on its owner token, not the kernel token");
    }

    private static SystemExecutionContext BuildTestContext(string name = "TestSystem")
    {
        return new SystemExecutionContext(
            name,
            SystemOrigin.Core,
            modId: null,
            faultSink: new NullModFaultSink(),
            nativeWorld: new NativeWorld());
    }

    private static (RestrictedModApi api, GameServices services) BuildApi(
        ManifestCapabilities caps, EngineLog? log = null)
    {
        var manifest = new ModManifest { Id = TestModId, Capabilities = caps };
        var services = new GameServices();
        var api = new RestrictedModApi(
            TestModId,
            manifest,
            new ModRegistry(),
            new ModContractStore(),
            services,
            new KernelCapabilityRegistry(),
            log: log);
        return (api, services);
    }

    private static ManifestCapabilities V2Caps()
    {
        string fqn = typeof(TestCombatEvent).FullName!;
        return ManifestCapabilities.Parse(
            new[] { $"kernel.publish:{fqn}", $"kernel.subscribe:{fqn}" },
            null);
    }

    private static ManifestCapabilities V2CapsPublishOnly()
    {
        return ManifestCapabilities.Parse(
            new[] { $"kernel.publish:{typeof(TestCombatEvent).FullName}" },
            null);
    }

    private static ManifestCapabilities V2CapsSubscribeOnly()
    {
        return ManifestCapabilities.Parse(
            new[] { $"kernel.subscribe:{typeof(TestCombatEvent).FullName}" },
            null);
    }
}
