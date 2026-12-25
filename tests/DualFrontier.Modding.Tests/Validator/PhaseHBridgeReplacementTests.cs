using System;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.ECS;
using DualFrontier.Modding.Tests.Pipeline;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Validator;

// Top level, because a manifest names its target by full name. They are not systems: the check looks
// at the attribute only.
[BridgeImplementation(Phase = 99, Replaceable = true)]
public sealed class PhaseH_ReplaceableBridgeFixture { }

[BridgeImplementation(Phase = 99, Replaceable = true)]
public sealed class PhaseH_AlternateReplaceableFixture { }

[BridgeImplementation(Phase = 99, Replaceable = false)]
public sealed class PhaseH_ProtectedBridgeFixture { }

public sealed class PhaseH_NoBridgeAttributeFixture { }

/// <summary>
/// Which entries of <see cref="ModManifest.Replaces"/> are refused, and under which error kind
/// (MOD_OS_ARCHITECTURE section 6.2, conflict resolution and protection). A conflict with an active
/// mod is covered in <c>ApplyAgainstActiveModsTests</c>.
/// </summary>
public sealed class PhaseHBridgeReplacementTests
{
    private const string Citation =
        "MOD_OS_ARCHITECTURE section 6.2, conflict resolution and protection";

    [Fact]
    public void Mod_WithReplaceableBridge_NoError()
    {
        LoadedMod mod = MakeMod(
            "com.example.replaceok",
            typeof(PhaseH_ReplaceableBridgeFixture).FullName!);

        ValidationReport report = new ContractValidator().Validate(
            new[] { mod }, Array.Empty<SystemBase>());

        report.IsValid.Should().BeTrue();
        report.Errors.Should().BeEmpty();
    }

    [Fact]
    public void Mod_WithProtectedSystemReplacement_ProducesError()
    {
        string targetFqn = typeof(PhaseH_ProtectedBridgeFixture).FullName!;
        LoadedMod mod = MakeMod("com.example.protected", targetFqn);

        ValidationReport report = new ContractValidator().Validate(
            new[] { mod }, Array.Empty<SystemBase>());

        report.IsValid.Should().BeFalse();
        ValidationError error = report.Errors.Should().ContainSingle().Subject;
        error.Kind.Should().Be(ValidationErrorKind.ProtectedSystemReplacement);
        error.ModId.Should().Be("com.example.protected");
        error.Message.Should().Contain("Replaceable=false",
            "the diagnostic must explain why the target is protected");
        error.Message.Should().Contain("Phase = 99",
            "the diagnostic must echo the phase value when the attribute is present");
        error.Message.Should().Contain(Citation);
    }

    [Fact]
    public void Mod_WithSystemMissingBridgeAttribute_ProducesProtectedError()
    {
        // A core system that is no bridge is protected as well, and the message says so instead of
        // naming a phase the system does not have.
        string targetFqn = typeof(PhaseH_NoBridgeAttributeFixture).FullName!;
        LoadedMod mod = MakeMod("com.example.noattr", targetFqn);

        ValidationReport report = new ContractValidator().Validate(
            new[] { mod }, Array.Empty<SystemBase>());

        report.IsValid.Should().BeFalse();
        ValidationError error = report.Errors.Should().ContainSingle().Subject;
        error.Kind.Should().Be(ValidationErrorKind.ProtectedSystemReplacement);
        error.Message.Should().Contain("attribute missing",
            "the diagnostic must explain that no [BridgeImplementation] is present");
        error.Message.Should().NotContain("Phase = ",
            "no phase value should appear when the attribute is missing");
    }

    [Fact]
    public void Mod_WithUnknownFqn_ProducesUnknownSystemReplacementError()
    {
        const string ghostFqn = "DualFrontier.Phase.H.Ghost.DoesNotExistAnywhere";
        LoadedMod mod = MakeMod("com.example.ghost", ghostFqn);

        ValidationReport report = new ContractValidator().Validate(
            new[] { mod }, Array.Empty<SystemBase>());

        report.IsValid.Should().BeFalse();
        ValidationError error = report.Errors.Should().ContainSingle().Subject;
        error.Kind.Should().Be(ValidationErrorKind.UnknownSystemReplacement);
        error.ModId.Should().Be("com.example.ghost");
        error.Message.Should().Contain(ghostFqn,
            "the diagnostic must echo the offending FQN");
        error.Message.Should().Contain(Citation);
    }

    /// <summary>
    /// A mod that has left can stay in memory, also over the end of its scene. What it holds is not there for a batch;
    /// what the batch and the active mods hold is.
    /// </summary>
    [Theory]
    [InlineData("nobody", false)]
    [InlineData("the batch", true)]
    [InlineData("an active mod", true)]
    [InlineData("a shared mod of the batch", true)]
    [InlineData("an active shared mod", true)]
    public void ATypeOfAnotherMod_IsFoundWhileItsModIsThere(string holder, bool isFound)
    {
        const string Target = "Tests.Replaced.Target";
        const string HolderId = "tests.replaced";
        bool isShared = holder.Contains("shared");
        AssemblyLoadContext context = isShared ? new SharedModLoadContext() : new ModLoadContext(HolderId);
        Assembly assembly = new WrittenAssembly(HolderId).WithReadableComponent(Target).LoadInto(context);
        var manifest = new ModManifest
        {
            Id = HolderId,
            Name = HolderId,
            Version = "1.0.0",
            Author = "Test",
            Kind = isShared ? ModKind.Shared : ModKind.Regular,
        };
        LoadedMod[] others = context is ModLoadContext own
            ? [new LoadedMod(HolderId, manifest, new StubMod(), own, Array.Empty<Type>())] : [];
        LoadedSharedMod[] shared = [new LoadedSharedMod(HolderId, manifest, context, assembly, Array.Empty<Type>())];
        LoadedMod mod = MakeMod("tests.replacer", Target);

        ValidationReport report = new ContractValidator().Validate(
            holder == "the batch" ? [mod, .. others] : [mod],
            Array.Empty<SystemBase>(),
            sharedMods: holder == "a shared mod of the batch" ? shared : null,
            activeMods: holder == "an active mod" ? others : null,
            activeSharedMods: holder == "an active shared mod" ? shared : null);

        report.Errors.Should().ContainSingle(error => error.ModId == "tests.replacer").Which.Kind.Should().Be(
            isFound ? ValidationErrorKind.ProtectedSystemReplacement : ValidationErrorKind.UnknownSystemReplacement);
        GC.KeepAlive(assembly);
    }

    [Fact]
    public void TwoMods_ReplacingSameFqn_ProducesBridgeReplacementConflictBothSides()
    {
        // One error for each side, so that a UI can mark both cards.
        string targetFqn = typeof(PhaseH_ReplaceableBridgeFixture).FullName!;
        LoadedMod a = MakeMod("com.example.a", targetFqn);
        LoadedMod b = MakeMod("com.example.b", targetFqn);

        ValidationReport report = new ContractValidator().Validate(
            new[] { a, b }, Array.Empty<SystemBase>());

        report.IsValid.Should().BeFalse();
        report.Errors.Should().HaveCount(2);
        report.Errors.Should().AllSatisfy(e =>
            e.Kind.Should().Be(ValidationErrorKind.BridgeReplacementConflict));

        ValidationError errA = report.Errors.Single(e => e.ModId == "com.example.a");
        errA.ConflictingModId.Should().Be("com.example.b",
            "A's error must reference B as the conflict partner");
        errA.Message.Should().Contain(Citation);

        ValidationError errB = report.Errors.Single(e => e.ModId == "com.example.b");
        errB.ConflictingModId.Should().Be("com.example.a",
            "B's error must reference A as the conflict partner");
        errB.Message.Should().Contain(Citation);
    }

    [Fact]
    public void Mod_WithEmptyReplaces_PhaseHEarlyOuts()
    {
        LoadedMod mod = MakeMod("com.example.empty", replaces: null);

        ValidationReport report = new ContractValidator().Validate(
            new[] { mod }, Array.Empty<SystemBase>());

        report.IsValid.Should().BeTrue();
        report.Errors.Should().BeEmpty(
            "Phase H must produce zero errors when no mod declares any replacements");
    }

    [Fact]
    public void Mod_WithMultipleReplaces_AllValidatedIndependently()
    {
        var manifest = new ModManifest
        {
            Id = "com.example.multi",
            Name = "com.example.multi",
            Version = "1.0.0",
            Author = "Test",
            Replaces = new[]
            {
                typeof(PhaseH_ReplaceableBridgeFixture).FullName!,
                typeof(PhaseH_ProtectedBridgeFixture).FullName!,
                "DualFrontier.Phase.H.Ghost.AlsoMissing",
            },
        };
        var context = new ModLoadContext("com.example.multi");
        var mod = new LoadedMod(
            "com.example.multi", manifest, new StubMod(), context, Array.Empty<Type>());

        ValidationReport report = new ContractValidator().Validate(
            new[] { mod }, Array.Empty<SystemBase>());

        report.IsValid.Should().BeFalse();
        report.Errors.Should().HaveCount(2);
        report.Errors.Should().Contain(e =>
            e.Kind == ValidationErrorKind.ProtectedSystemReplacement,
            "the protected target must surface ProtectedSystemReplacement");
        report.Errors.Should().Contain(e =>
            e.Kind == ValidationErrorKind.UnknownSystemReplacement,
            "the missing FQN must surface UnknownSystemReplacement");
        report.Errors.Should().NotContain(e =>
            e.Message.Contains(typeof(PhaseH_ReplaceableBridgeFixture).FullName!),
            "the valid replacement must not produce any error");
    }

    [Fact]
    public void TwoMods_ReplacingDifferentFqns_NoConflict()
    {
        LoadedMod a = MakeMod(
            "com.example.a",
            typeof(PhaseH_ReplaceableBridgeFixture).FullName!);
        LoadedMod b = MakeMod(
            "com.example.b",
            typeof(PhaseH_AlternateReplaceableFixture).FullName!);

        ValidationReport report = new ContractValidator().Validate(
            new[] { a, b }, Array.Empty<SystemBase>());

        report.IsValid.Should().BeTrue();
        report.Errors.Should().BeEmpty();
    }

    private static LoadedMod MakeMod(string modId, string? replaces)
    {
        var manifest = new ModManifest
        {
            Id = modId,
            Name = modId,
            Version = "1.0.0",
            Author = "Test",
            Replaces = replaces is null
                ? Array.Empty<string>()
                : new[] { replaces },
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
