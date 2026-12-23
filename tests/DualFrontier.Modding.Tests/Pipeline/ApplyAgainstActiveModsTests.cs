using System;
using System.Collections.Generic;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Modding;
using DualFrontier.Contracts.Sdk;
using DualFrontier.Core.ECS;
using DualFrontier.Modding.Tests.Weather;
using Xunit;
using TickRates = DualFrontier.Contracts.Attributes.TickRates;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// A batch is judged against the active mods as if they were in it (MOD_OS_ARCHITECTURE section
/// 8.2, the stages of Apply): what one batch would accept or refuse, two batches do too.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class ApplyAgainstActiveModsTests
{
    private const string Active = "tests.active.provider";
    private const string Added = "tests.active.added";
    private const string Bystander = "tests.active.bystander";
    private const string Vendor = "dualfrontier.weather.contracts";

    [Theory]
    [InlineData(null, true)]
    [InlineData("^1.0.0", true)]
    [InlineData("^2.0.0", false)]
    public void ADependencyOnAnActiveMod_IsPresent_AndItsVersionIsChecked(string? constraint, bool loads)
    {
        using var h = new ApplyHarness();
        MustApply(h, h.Add(Active, _ => { }));

        PipelineResult result = h.Apply(h.Add(Added, _ => { }, manifest: Manifest(
            Added, ModDependency.Required(Active, constraint is null ? null : VersionConstraint.Parse(constraint)))));

        result.Success.Should().Be(loads, ApplyHarness.Describe(result));
        if (!loads)
        {
            result.Errors.Should().ContainSingle(e =>
                e.ModId == Added && e.Kind == ValidationErrorKind.IncompatibleVersion);
        }
    }

    /// <summary>
    /// The provider is a shared mod of version 0.1.0, in the same batch or active already.
    /// </summary>
    [Theory]
    [InlineData("^0.1.0", true, true)]
    [InlineData("^0.1.0", false, true)]
    [InlineData("^99.0.0", true, false)]
    [InlineData("^99.0.0", false, false)]
    public void AVersionConstraintOnASharedMod_IsChecked(string constraint, bool sharedIsActive, bool loads)
    {
        using var h = new ApplyHarness();
        string dependent = h.Add(Added, _ => { }, manifest: Manifest(
            Added, ModDependency.Required(Vendor, VersionConstraint.Parse(constraint))));
        if (sharedIsActive)
            MustApply(h, WeatherHarness.ContractsPath);

        PipelineResult result = sharedIsActive
            ? h.Apply(dependent)
            : h.Apply(WeatherHarness.ContractsPath, dependent);

        result.Success.Should().Be(loads, ApplyHarness.Describe(result));
        if (!loads)
        {
            result.Errors.Should().ContainSingle(e =>
                e.ModId == Added && e.Kind == ValidationErrorKind.IncompatibleVersion
                && e.Message.Contains(Vendor));
        }
    }

    [Fact]
    public void AnActiveModsConstraintOnAnAddedSharedMod_IsChecked()
    {
        using var h = new ApplyHarness();
        MustApply(h, h.Add(Active, _ => { }, manifest: Manifest(
            Active, ModDependency.Optional(Vendor, VersionConstraint.Parse("^99.0.0")))));

        PipelineResult result = h.Apply(WeatherHarness.ContractsPath);

        result.Errors.Should().ContainSingle(e =>
            e.ModId == Active && e.Kind == ValidationErrorKind.IncompatibleVersion);
    }

    /// <summary>
    /// The active mod came without its optional dependency. That dependency, added later and in need
    /// of the active mod, closes a cycle, as the two in one batch do.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACycle_IsRefused_InOneBatchAndOverTwo(bool overTwoBatches)
    {
        using var h = new ApplyHarness();
        string first = h.Add(Active, _ => { }, manifest: Manifest(Active, ModDependency.Optional(Added)));
        if (overTwoBatches)
            MustApply(h, first);
        string second = h.Add(Added, _ => { }, manifest: Manifest(Added, ModDependency.Required(Active)));

        PipelineResult result = overTwoBatches ? h.Apply(second) : h.Apply(first, second);

        result.Success.Should().BeFalse();
        result.Errors.Select(e => e.Kind).Should().AllBeEquivalentTo(ValidationErrorKind.CyclicDependency);
        result.Errors.Should().Contain(e => e.ModId == Added && e.Message.Contains(Active));
        result.Errors.Should().HaveCount(overTwoBatches ? 1 : 2, "an active mod is not refused");
    }

    [Fact]
    public void AnActiveModsOptionalDependency_LoadsLater_WhenItClosesNoCycle()
    {
        using var h = new ApplyHarness();
        MustApply(h, h.Add(Active, _ => { }, manifest: Manifest(Active, ModDependency.Optional(Added))));

        MustApply(h, h.Add(Added, _ => { }));
    }

    /// <summary>
    /// The provider declares a token in its manifest and owns no type in the ledger, so the manifest
    /// of the active mod is the only place that can satisfy the requirement.
    /// </summary>
    [Fact]
    public void ACapabilityThatAnActiveRegularModProvides_IsFound()
    {
        const string token = "mod." + Active + ".publish:Some.Event";
        using var h = new ApplyHarness();
        MustApply(h, h.Add(Active, _ => { }, manifest: new ModManifest
        {
            Id = Active, Name = Active, Version = "1.0.0",
            Capabilities = ManifestCapabilities.Parse(null, new[] { token }),
        }));

        PipelineResult result = h.Apply(h.Add(Added, _ => { }, manifest: new ModManifest
        {
            Id = Added, Name = Added, Version = "1.0.0",
            Dependencies = new[] { ModDependency.Required(Active) },
            Capabilities = ManifestCapabilities.Parse(new[] { token }, null),
        }));

        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
    }

    /// <summary>
    /// The active mod loaded while its optional dependency was absent. The constraint binds as
    /// soon as the dependency arrives.
    /// </summary>
    [Fact]
    public void AnActiveModsConstraintOnTheAddedMod_IsChecked()
    {
        using var h = new ApplyHarness();
        MustApply(h, h.Add(Active, _ => { }, manifest: Manifest(
            Active, ModDependency.Optional(Added, VersionConstraint.Parse("^2.0.0")))));

        PipelineResult result = h.Apply(h.Add(Added, _ => { }));

        result.Errors.Should().ContainSingle(e =>
            e.ModId == Active && e.Kind == ValidationErrorKind.IncompatibleVersion);
        h.ActiveIds().Should().Equal(Active);
    }

    /// <summary>
    /// The weather mod needs the types and the capability tokens of its shared vendor, and here the
    /// vendor came with an earlier batch.
    /// </summary>
    [Fact]
    public void AnActiveSharedVendor_SatisfiesPresenceAndCapabilities()
    {
        using var h = new ApplyHarness();
        MustApply(h, WeatherHarness.ContractsPath);

        PipelineResult result = h.Apply(WeatherHarness.WeatherPath);

        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
    }

    [Fact]
    public void AWriteConflictWithAnActiveMod_NamesBothMods()
    {
        using var h = new ApplyHarness();
        MustApply(h, h.Add(Active, api => api.RegisterSystem<WriterA>(), new[] { typeof(WriterA) }));

        PipelineResult result = h.Apply(
            h.Add(Added, api => api.RegisterSystem<WriterB>(), new[] { typeof(WriterB) }));

        ValidationError error = result.Errors.Should().ContainSingle().Subject;
        error.Kind.Should().Be(ValidationErrorKind.WriteWriteConflict);
        error.ModId.Should().Be(Added);
        error.ConflictingModId.Should().Be(Active);
    }

    [Fact]
    public void AReplacementOfASystemAnActiveModReplaces_IsRefused()
    {
        using var h = new ApplyHarness(new Bridge());
        MustApply(h, h.Add(Active, _ => { }, manifest: Replacing(Active)));

        PipelineResult result = h.Apply(h.Add(Added, _ => { }, manifest: Replacing(Added)));

        ValidationError error = result.Errors.Should().ContainSingle().Subject;
        error.Kind.Should().Be(ValidationErrorKind.BridgeReplacementConflict);
        error.ModId.Should().Be(Added);
        error.ConflictingModId.Should().Be(Active);
    }

    /// <summary>
    /// Every graph is built from the registry, and the registry always holds the core bridge. The
    /// replacement must therefore be applied to each graph while the replacing mod is active, and
    /// end with it (MOD_OS_ARCHITECTURE section 6.3, reversal).
    /// </summary>
    [Fact]
    public void AReplacedBridge_StaysOutOfEveryGraph_UntilItsReplacerLeaves()
    {
        using var h = new ApplyHarness(new Bridge());
        MustApply(h, h.Add(Active, _ => { }, manifest: Replacing(Active)));
        h.Schedules<Bridge>().Should().BeFalse();

        MustApply(h, h.Add(Bystander, _ => { }));
        h.Schedules<Bridge>().Should().BeFalse("another mod was applied");

        h.Pipeline.UnloadMod(Bystander).Should().BeEmpty();
        h.Schedules<Bridge>().Should().BeFalse("another mod was unloaded");

        h.Pipeline.UnloadMod(Active).Should().BeEmpty();
        h.Schedules<Bridge>().Should().BeTrue("nothing replaces it any more");
    }

    /// <summary>
    /// A replacement usually writes what the bridge wrote. The bridge is not in the graph then, so
    /// there is one writer.
    /// </summary>
    [Fact]
    public void AReplacementMayWriteWhatTheBridgeWrites()
    {
        using var h = new ApplyHarness(new WritingBridge());

        MustApply(h, h.Add(
            Active, api => api.RegisterSystem<WriterA>(), new[] { typeof(WriterA) },
            Replacing(Active, typeof(WritingBridge))));

        h.Schedules<WritingBridge>().Should().BeFalse();
    }

    /// <summary>The writes of a bridge count for nobody while an active mod replaces it.</summary>
    [Fact]
    public void AnAddedModMayWriteWhatABridgeWrote_ThatAnActiveModReplaces()
    {
        using var h = new ApplyHarness(new WritingBridge());
        MustApply(h, h.Add(Active, _ => { }, manifest: Replacing(Active, typeof(WritingBridge))));

        MustApply(h, h.Add(Added, api => api.RegisterSystem<WriterA>(), new[] { typeof(WriterA) }));
    }

    [Fact]
    public void AModThatDoesNotReplaceTheBridge_StillConflictsWithIt()
    {
        using var h = new ApplyHarness(new WritingBridge());

        PipelineResult result = h.Apply(
            h.Add(Added, api => api.RegisterSystem<WriterA>(), new[] { typeof(WriterA) }));

        result.Errors.Should().ContainSingle(e =>
            e.ModId == Added && e.Kind == ValidationErrorKind.WriteWriteConflict);
    }

    /// <summary>
    /// The bridge comes back when its replacer leaves, and here it cannot: it throws, or a mod that
    /// stays writes what it writes. The graph in force must lose the systems of the unloaded mod all
    /// the same, and keep those of the others.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhenTheReplacedBridgeCannotComeBack_TheUnloadedModStillStopsRunning(bool bridgeThrows)
    {
        using var h = new ApplyHarness();
        SystemBase bridge = bridgeThrows ? new ThrowingBridge() : new WritingBridge();
        h.Registry.SetCoreSystems(new[] { bridge });
        var replacement = new Counter();
        var bystander = new Counter();
        MustApply(h, h.Add(
            Active, api => api.RegisterSystem(_ => new CountingSystem(replacement)),
            manifest: Replacing(Active, bridge.GetType())));
        MustApply(h, h.Add(
            Bystander, api => api.RegisterSystem(_ => new CountingWriter(bystander)),
            new[] { typeof(CountingWriter) }));
        h.Tick();
        replacement.Ticks.Should().Be(1);

        IReadOnlyList<ValidationWarning> warnings = h.Pipeline.UnloadMod(Active);
        h.Tick();

        warnings.Should().ContainSingle(w => w.ModId == Active && w.Message.Contains("step 4 failed"));
        h.ActiveIds().Should().Equal(Bystander);
        replacement.Ticks.Should().Be(1, "its assembly is unloading");
        bystander.Ticks.Should().Be(2);

        // The graph must still know whose systems it holds, or a fault would stop nothing.
        ((IModFaultSink)h.Scheduler).ReportFault(Bystander, "deliberate fault");
        h.Tick();
        bystander.Ticks.Should().Be(2);
    }

    private static void MustApply(ApplyHarness h, string path)
    {
        PipelineResult result = h.Apply(path);
        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
    }

    private static ModManifest Manifest(string id, params ModDependency[] dependencies)
        => new() { Id = id, Name = id, Version = "1.0.0", Dependencies = dependencies };

    private static ModManifest Replacing(string id, Type? bridge = null)
        => new()
        {
            Id = id, Name = id, Version = "1.0.0",
            Replaces = new[] { (bridge ?? typeof(Bridge)).FullName! },
        };

    public sealed class Counter
    {
        public int Ticks;
    }

    public struct Written : IComponent { public int Value; }

    [BridgeImplementation(Replaceable = true)]
    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.NORMAL)]
    public sealed class Bridge : SystemBase
    {
        public override void Update(float delta) { }
    }

    [BridgeImplementation(Replaceable = true)]
    [SystemAccess(reads: new Type[0], writes: new[] { typeof(Written) })]
    [TickRate(TickRates.NORMAL)]
    public sealed class WritingBridge : SystemBase
    {
        public override void Update(float delta) { }
    }

    [BridgeImplementation(Replaceable = true)]
    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.NORMAL)]
    public sealed class ThrowingBridge : SystemBase
    {
        protected override void OnInitialize()
            => throw new InvalidOperationException("deliberate bridge failure");
        public override void Update(float delta) { }
    }

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.REALTIME)]
    public sealed class CountingSystem : ISimulationSystem
    {
        private readonly Counter _counter;
        public CountingSystem(Counter counter) => _counter = counter;
        public void Initialize(ISystemContext context) { }
        public void Tick(ISystemContext context) => _counter.Ticks++;
        public void OnDispose() { }
    }

    [SystemAccess(reads: new Type[0], writes: new[] { typeof(Written) })]
    [TickRate(TickRates.REALTIME)]
    public sealed class CountingWriter : ISimulationSystem
    {
        private readonly Counter _counter;
        public CountingWriter(Counter counter) => _counter = counter;
        public void Initialize(ISystemContext context) { }
        public void Tick(ISystemContext context) => _counter.Ticks++;
        public void OnDispose() { }
    }

    [SystemAccess(reads: new Type[0], writes: new[] { typeof(Written) })]
    [TickRate(TickRates.NORMAL)]
    public sealed class WriterA : ISimulationSystem
    {
        public void Initialize(ISystemContext context) { }
        public void Tick(ISystemContext context) { }
        public void OnDispose() { }
    }

    [SystemAccess(reads: new Type[0], writes: new[] { typeof(Written) })]
    [TickRate(TickRates.NORMAL)]
    public sealed class WriterB : ISimulationSystem
    {
        public void Initialize(ISystemContext context) { }
        public void Tick(ISystemContext context) { }
        public void OnDispose() { }
    }

    [Fact]
    public void WhenTheReplacedBridgeCannotComeBack_TheSystemsThatStayKeepTheirOrder()
    {
        const string replacer = "tests.order.replacer";
        using var h = new ApplyHarness();
        h.Registry.SetCoreSystems(new SystemBase[] { new ThrowingBridge() });
        h.Apply(h.Add(replacer, _ => { }, manifest: new ModManifest
        {
            Id = replacer, Name = replacer, Version = "1.0.0",
            Replaces = new[] { typeof(ThrowingBridge).FullName! },
        })).Success.Should().BeTrue();
        h.Apply(h.Add("tests.order.pair", api =>
        {
            api.RegisterSystem<OrderedReader>();
            api.RegisterSystem<OrderedWriter>();
        })).Success.Should().BeTrue();

        h.Pipeline.UnloadMod(replacer).Should().ContainSingle();
        TickOrder.Clear();
        h.Tick();

        TickOrder.Should().Equal("writer", "reader");
    }

    private static readonly List<string> TickOrder = new();

    public struct OrderedComponent : IComponent
    {
        public int Value;
    }

    [SystemAccess(reads: new Type[0], writes: new[] { typeof(OrderedComponent) })]
    [TickRate(TickRates.REALTIME)]
    public sealed class OrderedWriter : ISimulationSystem
    {
        public void Initialize(ISystemContext context) { }
        public void Tick(ISystemContext context) => TickOrder.Add("writer");
        public void OnDispose() { }
    }

    [SystemAccess(reads: new[] { typeof(OrderedComponent) }, writes: new Type[0])]
    [TickRate(TickRates.REALTIME)]
    public sealed class OrderedReader : ISimulationSystem
    {
        public void Initialize(ISystemContext context) { }
        public void Tick(ISystemContext context) => TickOrder.Add("reader");
        public void OnDispose() { }
    }
}
