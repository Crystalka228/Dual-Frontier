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

    private static void MustApply(ApplyHarness h, string path)
    {
        PipelineResult result = h.Apply(path);
        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
    }

    private static ModManifest Manifest(string id, params ModDependency[] dependencies)
        => new() { Id = id, Name = id, Version = "1.0.0", Dependencies = dependencies };

    private static ModManifest Replacing(string id)
        => new() { Id = id, Name = id, Version = "1.0.0", Replaces = new[] { typeof(Bridge).FullName! } };

    public struct Written : IComponent { public int Value; }

    [BridgeImplementation(Replaceable = true)]
    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.NORMAL)]
    public sealed class Bridge : SystemBase
    {
        public override void Update(float delta) { }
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
}
