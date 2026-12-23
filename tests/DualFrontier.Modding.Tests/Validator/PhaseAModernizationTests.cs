using System;
using System.Collections.Generic;
using System.Linq;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.ECS;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Validator;

/// <summary>
/// The kernel API version that a mod asks for (MOD_OS_ARCHITECTURE section 7, three SemVer axes:
/// axis 1). A manifest without <see cref="ModManifest.ApiVersion"/> is judged by
/// <see cref="ModManifest.RequiresContractsVersion"/>, and the error kind says which of the two
/// fields was at fault.
/// </summary>
public sealed class PhaseAModernizationTests
{
    [Fact]
    public void V1Manifest_WithCompatibleRequiresContractsVersion_NoError()
    {
        LoadedMod mod = MakeV1Mod("com.example.v1ok", "2.0.0");

        ValidationReport report = new ContractValidator().Validate(
            new[] { mod }, Array.Empty<SystemBase>());

        report.IsValid.Should().BeTrue();
        report.Errors.Should().BeEmpty();
    }

    [Fact]
    public void V1Manifest_WithIncompatibleRequiresContractsVersion_ProducesIncompatibleContractsVersionError()
    {
        // Another major than the current one.
        LoadedMod mod = MakeV1Mod("com.example.v1bad", "1.0.0");

        ValidationReport report = new ContractValidator().Validate(
            new[] { mod }, Array.Empty<SystemBase>());

        report.IsValid.Should().BeFalse();
        ValidationError error = report.Errors.Should().ContainSingle().Subject;
        error.Kind.Should().Be(ValidationErrorKind.IncompatibleContractsVersion);
        error.ModId.Should().Be("com.example.v1bad");
    }

    [Fact]
    public void V2Manifest_WithCompatibleApiVersion_NoError()
    {
        LoadedMod mod = MakeV2Mod(
            "com.example.v2ok",
            VersionConstraint.Parse("^2.0.0"));

        ValidationReport report = new ContractValidator().Validate(
            new[] { mod }, Array.Empty<SystemBase>());

        report.IsValid.Should().BeTrue();
        report.Errors.Should().BeEmpty();
    }

    [Fact]
    public void V2Manifest_WithIncompatibleApiVersion_ProducesIncompatibleVersionError()
    {
        LoadedMod mod = MakeV2Mod(
            "com.example.v2bad",
            VersionConstraint.Parse("^99.0.0"));

        ValidationReport report = new ContractValidator().Validate(
            new[] { mod }, Array.Empty<SystemBase>());

        report.IsValid.Should().BeFalse();
        ValidationError error = report.Errors.Should().ContainSingle().Subject;
        error.Kind.Should().Be(ValidationErrorKind.IncompatibleVersion);
        error.ModId.Should().Be("com.example.v2bad");
        error.Message.Should().Contain("MOD_OS_ARCHITECTURE section 7, three SemVer axes: axis 1");
    }

    [Fact]
    public void V2Manifest_WithCaretAcceptsCompatibleMinorBump_NoError()
    {
        // The validator compares with the version of this build only, so a higher minor is tried on
        // the constraint itself.
        VersionConstraint constraint = VersionConstraint.Parse("^2.0.0");
        constraint.IsSatisfiedBy(new ContractsVersion(2, 5, 3))
            .Should().BeTrue("caret pins major and accepts higher minor/patch");

        LoadedMod mod = MakeV2Mod(
            "com.example.caret",
            VersionConstraint.Parse("^2.0.0"));

        ValidationReport report = new ContractValidator().Validate(
            new[] { mod }, Array.Empty<SystemBase>());

        report.IsValid.Should().BeTrue();
    }

    [Fact]
    public void V2Manifest_WithExactConstraintRequiresExactMatch()
    {
        // Not a literal: the case is about equality, and must hold for whatever the current
        // version is.
        ContractsVersion current = ContractsVersion.Current;

        LoadedMod ok = MakeV2Mod(
            "com.example.exactok",
            VersionConstraint.Parse(current.ToString()));

        ValidationReport okReport = new ContractValidator().Validate(
            new[] { ok }, Array.Empty<SystemBase>());

        okReport.IsValid.Should().BeTrue($"exact {current} == current {current}");

        var aboveCurrent = new ContractsVersion(current.Major, current.Minor, current.Patch + 1);
        LoadedMod bad = MakeV2Mod(
            "com.example.exactbad",
            VersionConstraint.Parse(aboveCurrent.ToString()));

        ValidationReport badReport = new ContractValidator().Validate(
            new[] { bad }, Array.Empty<SystemBase>());

        badReport.IsValid.Should().BeFalse();
        badReport.Errors.Should().ContainSingle()
            .Which.Kind.Should().Be(ValidationErrorKind.IncompatibleVersion);
    }

    private static LoadedMod MakeV1Mod(string modId, string requiresVersion)
    {
        var manifest = new ModManifest
        {
            Id = modId,
            Name = modId,
            Version = "1.0.0",
            Author = "Test",
            RequiresContractsVersion = requiresVersion,
        };
        var context = new ModLoadContext(modId);
        IMod instance = new StubMod();
        return new LoadedMod(modId, manifest, instance, context, Array.Empty<Type>());
    }

    private static LoadedMod MakeV2Mod(string modId, VersionConstraint apiVersion)
    {
        var manifest = new ModManifest
        {
            Id = modId,
            Name = modId,
            Version = "1.0.0",
            Author = "Test",
            ApiVersion = apiVersion,
        };
        var context = new ModLoadContext(modId);
        IMod instance = new StubMod();
        return new LoadedMod(modId, manifest, instance, context, Array.Empty<Type>());
    }

    private sealed class StubMod : IMod
    {
        public void Initialize(IModApi api) { }
        public void Unload() { }
    }
}
