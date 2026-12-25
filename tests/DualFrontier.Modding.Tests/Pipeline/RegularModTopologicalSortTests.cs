using System;
using System.Collections.Generic;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// The load order of the mods of a batch, and the refusal of a dependency cycle
/// (MOD_OS_ARCHITECTURE section 5.5, cycle rules). Regular and shared mods are ordered separately,
/// each by the dependencies on its own kind.
/// </summary>
public sealed class RegularModTopologicalSortTests
{
    private const string Citation = "MOD_OS_ARCHITECTURE section 5.5, cycle rules";

    [Fact]
    public void RegularMods_Acyclic_LoadsInTopologicalOrder()
    {
        var modA = new ModManifest
        {
            Id = "tests.regular.a",
            Kind = ModKind.Regular,
            Dependencies = new[] { ModDependency.Required("tests.regular.b") },
        };
        var modB = new ModManifest
        {
            Id = "tests.regular.b",
            Kind = ModKind.Regular,
            Dependencies = new[] { ModDependency.Required("tests.regular.c") },
        };
        var modC = new ModManifest
        {
            Id = "tests.regular.c",
            Kind = ModKind.Regular,
        };
        var manifestsById = new Dictionary<string, ModManifest>(StringComparer.Ordinal)
        {
            ["tests.regular.a"] = modA,
            ["tests.regular.b"] = modB,
            ["tests.regular.c"] = modC,
        };

        (IReadOnlyList<ModManifest> sorted, IReadOnlyList<ValidationError> cycleErrors) =
            ModIntegrationPipeline.TopoSortRegularMods(
                new[] { modA, modB, modC },  // input order intentionally NOT topological
                manifestsById);

        cycleErrors.Should().BeEmpty();
        sorted.Should().HaveCount(3);
        sorted[0].Id.Should().Be("tests.regular.c",
            "c has no dependencies and must be loaded first");
        sorted[1].Id.Should().Be("tests.regular.b",
            "b depends only on c and must be loaded second");
        sorted[2].Id.Should().Be("tests.regular.a",
            "a depends on b and must be loaded last");
    }

    [Fact]
    public void RegularModCycle_TwoMods_ProducesCyclicDependencyErrors()
    {
        var modA = new ModManifest
        {
            Id = "tests.regular.a",
            Kind = ModKind.Regular,
            Dependencies = new[] { ModDependency.Required("tests.regular.b") },
        };
        var modB = new ModManifest
        {
            Id = "tests.regular.b",
            Kind = ModKind.Regular,
            Dependencies = new[] { ModDependency.Required("tests.regular.a") },
        };
        var manifestsById = new Dictionary<string, ModManifest>(StringComparer.Ordinal)
        {
            ["tests.regular.a"] = modA,
            ["tests.regular.b"] = modB,
        };

        (IReadOnlyList<ModManifest> sorted, IReadOnlyList<ValidationError> cycleErrors) =
            ModIntegrationPipeline.TopoSortRegularMods(new[] { modA, modB }, manifestsById);

        sorted.Should().BeEmpty(
            "every manifest is part of the cycle and none can be processed");
        cycleErrors.Should().HaveCount(2);
        cycleErrors.Should().OnlyContain(e => e.Kind == ValidationErrorKind.CyclicDependency);
        cycleErrors.Should().Contain(e =>
            e.ModId == "tests.regular.a" && e.Message.Contains("tests.regular.b"));
        cycleErrors.Should().Contain(e =>
            e.ModId == "tests.regular.b" && e.Message.Contains("tests.regular.a"));
        cycleErrors.Should().OnlyContain(e => e.Message.Contains(Citation));
    }

    [Fact]
    public void RegularModCycle_ThreeMods_ProducesCyclicDependencyErrors()
    {
        var modA = new ModManifest
        {
            Id = "tests.regular.a",
            Kind = ModKind.Regular,
            Dependencies = new[] { ModDependency.Required("tests.regular.b") },
        };
        var modB = new ModManifest
        {
            Id = "tests.regular.b",
            Kind = ModKind.Regular,
            Dependencies = new[] { ModDependency.Required("tests.regular.c") },
        };
        var modC = new ModManifest
        {
            Id = "tests.regular.c",
            Kind = ModKind.Regular,
            Dependencies = new[] { ModDependency.Required("tests.regular.a") },
        };
        var manifestsById = new Dictionary<string, ModManifest>(StringComparer.Ordinal)
        {
            ["tests.regular.a"] = modA,
            ["tests.regular.b"] = modB,
            ["tests.regular.c"] = modC,
        };

        (IReadOnlyList<ModManifest> sorted, IReadOnlyList<ValidationError> cycleErrors) =
            ModIntegrationPipeline.TopoSortRegularMods(new[] { modA, modB, modC }, manifestsById);

        sorted.Should().BeEmpty();
        cycleErrors.Should().HaveCount(3);
        cycleErrors.Should().OnlyContain(e => e.Kind == ValidationErrorKind.CyclicDependency);
        cycleErrors.Should().Contain(e =>
            e.ModId == "tests.regular.a" && e.Message.Contains("with: tests.regular.b, tests.regular.c. "));
        cycleErrors.Should().Contain(e =>
            e.ModId == "tests.regular.b" && e.Message.Contains("with: tests.regular.a, tests.regular.c. "));
        cycleErrors.Should().Contain(e =>
            e.ModId == "tests.regular.c" && e.Message.Contains("with: tests.regular.a, tests.regular.b. "));
    }

    [Fact]
    public void RegularMod_DependsOnSharedMod_NotInRegularCycleGraph()
    {
        var regularA = new ModManifest
        {
            Id = "tests.regular.a",
            Kind = ModKind.Regular,
            Dependencies = new[] { ModDependency.Required("tests.shared.b") },
        };
        var sharedB = new ModManifest
        {
            Id = "tests.shared.b",
            Kind = ModKind.Shared,
        };
        var manifestsById = new Dictionary<string, ModManifest>(StringComparer.Ordinal)
        {
            ["tests.regular.a"] = regularA,
            ["tests.shared.b"] = sharedB,
        };

        (IReadOnlyList<ModManifest> sorted, IReadOnlyList<ValidationError> cycleErrors) =
            ModIntegrationPipeline.TopoSortRegularMods(new[] { regularA }, manifestsById);

        cycleErrors.Should().BeEmpty(
            "regular cycle detection ignores edges to shared mods");
        sorted.Should().ContainSingle().Which.Id.Should().Be("tests.regular.a");
    }

    [Fact]
    public void RegularMod_DependsOnMissingMod_NotInRegularCycleGraph()
    {
        var regularA = new ModManifest
        {
            Id = "tests.regular.a",
            Kind = ModKind.Regular,
            Dependencies = new[] { ModDependency.Required("tests.regular.missing") },
        };
        var manifestsById = new Dictionary<string, ModManifest>(StringComparer.Ordinal)
        {
            ["tests.regular.a"] = regularA,
        };

        (IReadOnlyList<ModManifest> sorted, IReadOnlyList<ValidationError> cycleErrors) =
            ModIntegrationPipeline.TopoSortRegularMods(new[] { regularA }, manifestsById);

        cycleErrors.Should().BeEmpty(
            "missing dependencies are not toposort concerns — they surface in CheckDependencyPresence");
        sorted.Should().ContainSingle().Which.Id.Should().Be("tests.regular.a");
    }

    [Fact]
    public void SharedMods_DependCycleStill_DetectedSeparately()
    {
        var sharedA = new ModManifest
        {
            Id = "tests.shared.a",
            Kind = ModKind.Shared,
            Dependencies = new[] { ModDependency.Required("tests.shared.b") },
        };
        var sharedB = new ModManifest
        {
            Id = "tests.shared.b",
            Kind = ModKind.Shared,
            Dependencies = new[] { ModDependency.Required("tests.shared.a") },
        };
        var manifestsById = new Dictionary<string, ModManifest>(StringComparer.Ordinal)
        {
            ["tests.shared.a"] = sharedA,
            ["tests.shared.b"] = sharedB,
        };

        (IReadOnlyList<ModManifest> sorted, IReadOnlyList<ValidationError> cycleErrors) =
            ModIntegrationPipeline.TopoSortSharedMods(new[] { sharedA, sharedB }, manifestsById);

        sorted.Should().BeEmpty();
        cycleErrors.Should().HaveCount(2);
        cycleErrors.Should().OnlyContain(e => e.Kind == ValidationErrorKind.CyclicDependency);
        cycleErrors.Should().OnlyContain(e => e.Message.Contains(Citation));
    }
}
