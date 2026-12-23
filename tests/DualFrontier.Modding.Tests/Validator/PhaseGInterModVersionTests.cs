using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Loader;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.ECS;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Validator;

/// <summary>
/// The version constraint of a dependency, against the version of the mod that provides it
/// (MOD_OS_ARCHITECTURE section 7, three SemVer axes: axis 3). An absent provider is not a version
/// fault; <see cref="ModIntegrationPipeline.CheckDependencyPresence"/> reports it. A regular mod with
/// a shared provider is covered at the pipeline, in <c>ApplyAgainstActiveModsTests</c>.
/// </summary>
public sealed class PhaseGInterModVersionTests
{
    [Fact]
    public void Mod_WithSatisfiedDepVersion_NoError()
    {
        LoadedMod a = MakeMod(
            "com.example.a",
            "1.0.0",
            ModDependency.Required("com.example.b", VersionConstraint.Parse("^1.0.0")));
        LoadedMod b = MakeMod("com.example.b", "1.5.0");

        ValidationReport report = new ContractValidator().Validate(
            new[] { a, b }, Array.Empty<SystemBase>());

        report.IsValid.Should().BeTrue();
        report.Errors.Should().BeEmpty();
    }

    [Fact]
    public void Mod_WithUnsatisfiedDepVersion_ProducesIncompatibleVersionError()
    {
        LoadedMod a = MakeMod(
            "com.example.a",
            "1.0.0",
            ModDependency.Required("com.example.b", VersionConstraint.Parse("^2.0.0")));
        LoadedMod b = MakeMod("com.example.b", "1.5.0");

        ValidationReport report = new ContractValidator().Validate(
            new[] { a, b }, Array.Empty<SystemBase>());

        report.IsValid.Should().BeFalse();
        ValidationError error = report.Errors.Should().ContainSingle().Subject;
        error.Kind.Should().Be(ValidationErrorKind.IncompatibleVersion);
        error.ModId.Should().Be("com.example.a",
            "the constraint that failed is on the dependent A, not the provider B");
        error.Message.Should().Contain("com.example.b",
            "the diagnostic must name the provider mod");
        error.Message.Should().Contain("MOD_OS_ARCHITECTURE section 7, three SemVer axes: axis 3");
    }

    [Fact]
    public void Mod_WithDepNullVersion_NoError()
    {
        LoadedMod a = MakeMod(
            "com.example.a",
            "1.0.0",
            ModDependency.Required("com.example.b"));
        LoadedMod b = MakeMod("com.example.b", "0.0.1");

        ValidationReport report = new ContractValidator().Validate(
            new[] { a, b }, Array.Empty<SystemBase>());

        report.IsValid.Should().BeTrue();
        report.Errors.Should().BeEmpty();
    }

    [Fact]
    public void Mod_WithMissingProvider_PhaseGSkipsSilently()
    {
        LoadedMod a = MakeMod(
            "com.example.a",
            "1.0.0",
            ModDependency.Required("com.example.absent", VersionConstraint.Parse("^1.0.0")));

        ValidationReport report = new ContractValidator().Validate(
            new[] { a }, Array.Empty<SystemBase>());

        report.IsValid.Should().BeTrue(
            "an absent provider is for the presence check of the pipeline to report");
        report.Errors.Should().BeEmpty();
    }

    [Fact]
    public void Mod_WithProviderInvalidVersionString_ProducesIncompatibleVersionError()
    {
        LoadedMod a = MakeMod(
            "com.example.a",
            "1.0.0",
            ModDependency.Required("com.example.b", VersionConstraint.Parse("^1.0.0")));
        LoadedMod b = MakeMod("com.example.b", "not.a.version");

        ValidationReport report = new ContractValidator().Validate(
            new[] { a, b }, Array.Empty<SystemBase>());

        report.IsValid.Should().BeFalse();
        ValidationError error = report.Errors.Should().ContainSingle().Subject;
        error.Kind.Should().Be(ValidationErrorKind.IncompatibleVersion);
        error.ModId.Should().Be("com.example.b",
            "the malformed version string is the provider's mistake");
        error.Message.Should().Contain("MOD_OS_ARCHITECTURE section 2.2, field reference");
        error.Message.Should().Contain("not.a.version",
            "the diagnostic must echo the offending version string");
    }

    [Fact]
    public void Mod_WithExactDepVersion_RequiresExactMatch()
    {
        LoadedMod aOk = MakeMod(
            "com.example.aok",
            "1.0.0",
            ModDependency.Required("com.example.bok", VersionConstraint.Parse("1.0.0")));
        LoadedMod bOk = MakeMod("com.example.bok", "1.0.0");

        ValidationReport okReport = new ContractValidator().Validate(
            new[] { aOk, bOk }, Array.Empty<SystemBase>());

        okReport.IsValid.Should().BeTrue("exact 1.0.0 matches provider 1.0.0");

        // One patch apart is already too far.
        LoadedMod aBad = MakeMod(
            "com.example.abad",
            "1.0.0",
            ModDependency.Required("com.example.bbad", VersionConstraint.Parse("1.0.0")));
        LoadedMod bBad = MakeMod("com.example.bbad", "1.0.1");

        ValidationReport badReport = new ContractValidator().Validate(
            new[] { aBad, bBad }, Array.Empty<SystemBase>());

        badReport.IsValid.Should().BeFalse();
        badReport.Errors.Should().ContainSingle()
            .Which.Kind.Should().Be(ValidationErrorKind.IncompatibleVersion);
        badReport.Errors[0].ModId.Should().Be("com.example.abad",
            "exact-mismatch attribution belongs to the dependent");
    }

    [Fact]
    public void Mod_WithCascadeFailure_BothErrorsReportedNotSkipped()
    {
        // B satisfies the constraint of A and is itself refused for its kernel API version. The
        // fault of a provider is not passed on to its dependent.
        LoadedMod a = MakeMod(
            "com.example.a",
            "1.0.0",
            ModDependency.Required("com.example.b", VersionConstraint.Parse("^1.0.0")));
        var bManifest = new ModManifest
        {
            Id = "com.example.b",
            Name = "com.example.b",
            Version = "1.5.0",
            Author = "Test",
            ApiVersion = VersionConstraint.Parse("^99.0.0"),
        };
        var bContext = new ModLoadContext("com.example.b");
        var b = new LoadedMod(
            "com.example.b", bManifest, new StubMod(), bContext, Array.Empty<Type>());

        ValidationReport report = new ContractValidator().Validate(
            new[] { a, b }, Array.Empty<SystemBase>());

        report.IsValid.Should().BeFalse();
        ValidationError error = report.Errors.Should().ContainSingle().Subject;
        error.Kind.Should().Be(ValidationErrorKind.IncompatibleVersion);
        error.ModId.Should().Be("com.example.b",
            "the failure is B's, and A's own constraint is satisfied");
    }

    [Fact]
    public void ASharedMod_WithUnsatisfiedDepVersion_IsReported()
    {
        LoadedSharedMod dependent = MakeSharedMod(
            "com.example.shared.a", "1.0.0",
            ModDependency.Required("com.example.shared.b", VersionConstraint.Parse("^2.0.0")));
        LoadedSharedMod provider = MakeSharedMod("com.example.shared.b", "1.0.0");

        ValidationReport report = new ContractValidator().Validate(
            Array.Empty<LoadedMod>(), Array.Empty<SystemBase>(),
            sharedMods: new[] { dependent, provider });

        ValidationError error = report.Errors.Should().ContainSingle().Subject;
        error.Kind.Should().Be(ValidationErrorKind.IncompatibleVersion);
        error.ModId.Should().Be("com.example.shared.a");
    }

    /// <summary>A shared mod that is active stays so, and a later batch may name it again.</summary>
    [Fact]
    public void AnActiveSharedModThatTheBatchNamesAgain_IsReportedOnce()
    {
        LoadedSharedMod active = MakeSharedMod(
            "com.example.shared.a", "1.0.0",
            ModDependency.Optional("com.example.b", VersionConstraint.Parse("^2.0.0")));
        LoadedMod added = MakeMod("com.example.b", "1.0.0");

        ValidationReport report = new ContractValidator().Validate(
            new[] { added }, Array.Empty<SystemBase>(),
            sharedMods: new[] { active }, activeSharedMods: new[] { active });

        report.Errors.Should().ContainSingle().Which.ModId.Should().Be("com.example.shared.a");
    }

    // The assembly stands for one that implements no IMod, which a shared mod must not.
    private static LoadedSharedMod MakeSharedMod(
        string modId, string version, params ModDependency[] dependencies)
        => new(
            modId,
            new ModManifest
            {
                Id = modId, Name = modId, Version = version, Kind = ModKind.Shared,
                Dependencies = dependencies,
            },
            AssemblyLoadContext.Default,
            typeof(ModManifest).Assembly,
            Array.Empty<Type>());

    private static LoadedMod MakeMod(string modId, string version, params ModDependency[] dependencies)
    {
        var manifest = new ModManifest
        {
            Id = modId,
            Name = modId,
            Version = version,
            Author = "Test",
            Dependencies = dependencies,
        };
        var context = new ModLoadContext(modId);
        return new LoadedMod(modId, manifest, new StubMod(), context, Array.Empty<Type>());
    }

    private sealed class StubMod : IMod
    {
        public void Initialize(IModApi api) { }
        public void Unload() { }
    }
}
