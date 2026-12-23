using System;
using System.Linq;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.ECS;
using DualFrontier.Modding.Tests.Pipeline;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Sharing;

/// <summary>
/// The validator refuses a regular mod whose assembly exports event or contract types and lets a shared mod
/// pass (MOD_OS_ARCHITECTURE section 5.7, contract types must live in shared mods).
/// </summary>
public sealed class ContractTypeInRegularModTests
{
    [Fact]
    public void RegularMod_WithIEventType_ProducesValidationError()
    {
        var loader = new ModLoader();
        LoadedMod bad = loader.LoadRegularMod(TestModPaths.BadRegularMod, sharedAlc: null);
        var validator = new ContractValidator();

        ValidationReport report = validator.Validate(new[] { bad }, Array.Empty<SystemBase>());

        report.IsValid.Should().BeFalse();
        ValidationError eventError = report.Errors.Should()
            .Contain(e =>
                e.Kind == ValidationErrorKind.ContractTypeInRegularMod &&
                e.ModId == "tests.bad.regular" &&
                e.Message.Contains("BadEvent") &&
                e.Message.Contains(nameof(IEvent)))
            .Subject;
        eventError.Message.Should().Contain("Fixture.BadRegularMod",
            "the diagnostic must name the offending assembly");
    }

    [Fact]
    public void RegularMod_WithIModContractType_ProducesValidationError()
    {
        var loader = new ModLoader();
        LoadedMod bad = loader.LoadRegularMod(TestModPaths.BadRegularMod, sharedAlc: null);
        var validator = new ContractValidator();

        ValidationReport report = validator.Validate(new[] { bad }, Array.Empty<SystemBase>());

        report.IsValid.Should().BeFalse();
        ValidationError contractError = report.Errors.Should()
            .Contain(e =>
                e.Kind == ValidationErrorKind.ContractTypeInRegularMod &&
                e.ModId == "tests.bad.regular" &&
                e.Message.Contains("BadContract") &&
                e.Message.Contains(nameof(IModContract)))
            .Subject;
        contractError.Message.Should().Contain("kind=\"shared\"",
            "the diagnostic must hint at the remediation — move the type to a shared mod");
    }

    [Fact]
    public void RegularMod_WithMultipleBadTypes_AccumulatesErrors()
    {
        var loader = new ModLoader();
        LoadedMod bad = loader.LoadRegularMod(TestModPaths.BadRegularMod, sharedAlc: null);
        var validator = new ContractValidator();

        ValidationReport report = validator.Validate(new[] { bad }, Array.Empty<SystemBase>());

        int phaseECount = report.Errors
            .Count(e => e.Kind == ValidationErrorKind.ContractTypeInRegularMod);
        phaseECount.Should().Be(2,
            "Phase E reports one error per offending type — BadEvent and BadContract.");
    }

    [Fact]
    public void SharedMod_WithIEventType_NoError()
    {
        var loader = new ModLoader();
        var sharedAlc = new SharedModLoadContext();
        // A shared mod never reaches the list of regular mods that the validator reads.
        _ = loader.LoadSharedMod(TestModPaths.SharedEvents, sharedAlc);
        var validator = new ContractValidator();

        ValidationReport report = validator.Validate(
            mods: Array.Empty<LoadedMod>(),
            coreSystems: Array.Empty<SystemBase>());

        report.Errors.Should().NotContain(e =>
            e.Kind == ValidationErrorKind.ContractTypeInRegularMod);
    }

    [Fact]
    public void GoodRegularMod_NoContractTypes_NoError()
    {
        var loader = new ModLoader();
        var sharedAlc = new SharedModLoadContext();
        // The publisher uses SharedTestEvent and defines no event of its own.
        _ = loader.LoadSharedMod(TestModPaths.SharedEvents, sharedAlc);
        LoadedMod publisher = loader.LoadRegularMod(TestModPaths.PublisherMod, sharedAlc);
        var validator = new ContractValidator();

        ValidationReport report = validator.Validate(
            new[] { publisher },
            Array.Empty<SystemBase>());

        report.Errors.Should().NotContain(e =>
            e.Kind == ValidationErrorKind.ContractTypeInRegularMod);
    }

    [Fact]
    public void Phase_E_RunsBeforeInitialize()
    {
        // Initialize of this mod throws, so a check that comes too late shows as another error.
        using var h = new ApplyHarness();

        PipelineResult result = h.Apply(TestModPaths.BadRegularMod);

        result.Success.Should().BeFalse();
        result.Errors.Should().Contain(e =>
            e.Kind == ValidationErrorKind.ContractTypeInRegularMod);
        result.Errors.Should().NotContain(
            e => e.Message.Contains("threw during Initialize"),
            "Phase E must reject the mod before IMod.Initialize is invoked — " +
            "BadMod.Initialize throws on call, so its absence here proves the " +
            "validation-precedes-initialization invariant.");
    }
}
