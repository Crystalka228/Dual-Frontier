using System.IO;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// A mod with a type that is built on an assembly which is not there. A regular mod is refused for it, unless
/// an optional dependency of the mod is absent: then it works without the type, a warning says so, and the
/// loader, the validator and the capability ledger agree on it. A shared mod is refused in any case
/// (MOD_OS_ARCHITECTURE section 5.3, loader rules).
/// </summary>
[Collection("GameLoopSerial")]
public sealed class TypesThatDoNotLoadTests
{
    private const string AbsentMod = "tests.types.absent";
    private const string PresentMod = "tests.types.present";

    [Fact]
    public void WithAnAbsentOptionalDependency_ARegularModWorksWithoutTheType_AndAWarningSaysSo()
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        const string id = "tests.types.regular";

        PipelineResult result = h.Apply(WriteMod(mods, id, optionalDependency: AbsentMod));

        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
        h.ActiveIds().Should().Equal(id);
        h.Pipeline.GetKernelCapabilitiesForTests().Capabilities
            .Should().BeEquivalentTo($"mod.{id}.read:{id}.Whole");
        result.Warnings.Should().ContainSingle(warning => warning.Message.Contains("do not load"))
            .Which.Should().Match<ValidationWarning>(warning => warning.ModId == id)
            .And.Subject.As<ValidationWarning>().Message.Should()
            .Contain($"'{id}'").And.Contain($"'{AbsentMod}'")
            .And.Contain($"'{id}.Broken' (System.IO.FileNotFoundException:").And.Contain($"{id}.vendor")
            .And.NotContain($"{id}.Whole").And.NotContain("<Module>");
    }

    [Theory]
    [InlineData(null)]
    [InlineData(PresentMod)]
    public void WithoutAnAbsentOptionalDependency_ARegularModIsRefused_ForTheMissingFile(string? optionalDependency)
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        const string id = "tests.types.lossy";
        string present = h.Add(PresentMod, _ => { });

        PipelineResult result = h.Apply(present, WriteMod(mods, id, optionalDependency));

        result.Success.Should().BeFalse();
        h.ActiveIds().Should().BeEmpty();
        ValidationError error = result.Errors.Should().ContainSingle().Subject;
        error.Message.Should()
            .Contain($"'{id}'").And.Contain(Path.Combine(id, id + ".dll"))
            .And.Contain($"'{id}.Broken' (System.IO.FileNotFoundException:").And.Contain($"{id}.vendor");
        error.FileAtFault.Should().BeTrue();
    }

    /// <summary>The optional dependency came with an earlier batch, so nothing excuses the missing file.</summary>
    [Fact]
    public void WithAnOptionalDependencyThatIsActive_ARegularModIsRefused()
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        h.Apply(h.Add(PresentMod, _ => { })).Success.Should().BeTrue();

        PipelineResult result = h.Apply(WriteMod(mods, "tests.types.late", optionalDependency: PresentMod));

        result.Errors.Should().ContainSingle().Which.Message.Should().Contain("'tests.types.late.Broken'");
        h.ActiveIds().Should().Equal(PresentMod);
    }

    [Fact]
    public void ManyTypesWithOneReason_AreCounted_AndTheFirstFiveNamed()
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        const string id = "tests.types.many";

        PipelineResult result = h.Apply(WriteMod(mods, id, optionalDependency: null, moreBroken: 6));

        result.Errors.Should().ContainSingle().Which.Message.Should()
            .Contain($"'{id}.Broken', '{id}.Broken1', '{id}.Broken2', '{id}.Broken3', '{id}.Broken4' and 2 more (")
            .And.NotContain("Broken5");
    }

    [Fact]
    public void ARegularMod_WithoutAnEntryPoint_IsToldWhatDidNotLoad()
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        const string id = "tests.types.pointless";

        PipelineResult result = h.Apply(WriteMod(mods, id, optionalDependency: AbsentMod, withEntryPoint: false));

        result.Success.Should().BeFalse();
        ApplyHarness.Describe(result).Should()
            .Contain("does not contain an IMod implementation").And.Contain($"{id}.vendor");
    }

    [Fact]
    public void ASharedMod_IsRefused_ForTheMissingFile()
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        const string id = "tests.types.shared";

        PipelineResult result = h.Apply(
            WriteMod(mods, id, optionalDependency: AbsentMod, withEntryPoint: false, kind: "shared"));

        ValidationError error = result.Errors.Should().ContainSingle().Subject;
        error.Message.Should().Contain("Failed to load shared mod").And.Contain($"{id}.vendor");
        error.FileAtFault.Should().BeTrue();
    }

    /// <summary>
    /// A mod with a component that loads and one whose interface is in <c>{id}.vendor</c>, an assembly that
    /// is written nowhere.
    /// </summary>
    private static string WriteMod(
        TemporaryMods mods, string id, string? optionalDependency, bool withEntryPoint = true, string kind = "regular",
        int moreBroken = 0)
    {
        string directory = Path.Combine(mods.Root, id);
        TestManifest.Write(
            directory, id, kind,
            more: optionalDependency is null
                ? ""
                : $$"""
                  "dependencies": [{ "id": "{{optionalDependency}}", "optional": true }]
                  """);

        WrittenAssembly assembly = new WrittenAssembly(id)
            .WithReadableComponent(id + ".Whole")
            .WithReadableComponent(id + ".Broken", WrittenAssembly.InterfaceOfAnAbsentAssembly(id + ".vendor"));
        for (int i = 1; i <= moreBroken; i++)
            assembly.WithReadableComponent(
                $"{id}.Broken{i}", WrittenAssembly.InterfaceOfAnAbsentAssembly(id + ".vendor"));
        if (withEntryPoint)
            assembly.WithEntryPoint(id + ".Entry");
        assembly.SaveTo(directory);
        return directory;
    }
}
