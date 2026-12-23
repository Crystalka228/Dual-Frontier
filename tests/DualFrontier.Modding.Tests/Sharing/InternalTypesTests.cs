using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Modding.Tests.Pipeline;
using Xunit;

namespace DualFrontier.Modding.Tests.Sharing;

/// <summary>
/// The two rules about what the assembly of a mod may hold differ for a type that is not exported. A regular
/// mod must not <em>export</em> an event, because another mod would try to use it (MOD_OS_ARCHITECTURE section
/// 5.7, contract types must live in shared mods). A shared mod has no <c>IMod</c> at all (section 5.3, loader
/// rules): the loader takes an internal one as an entry point too.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class InternalTypesTests
{
    [Fact]
    public void ARegularMod_WithAnInternalEvent_Loads()
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        const string id = "tests.internal.regular";
        string path = mods.Write(id, "regular");
        new WrittenAssembly(id).WithEntryPoint(id + ".Entry").WithInternalEvent(id + ".OwnEvent").SaveTo(path);

        PipelineResult result = h.Apply(path);

        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
        h.ActiveIds().Should().Equal(id);
    }

    [Fact]
    public void ARegularMod_WithAnInternalEntryPoint_Loads()
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        const string id = "tests.internal.entry";
        string path = mods.Write(id, "regular");
        new WrittenAssembly(id).WithEntryPoint(id + ".Entry", isPublic: false).SaveTo(path);

        PipelineResult result = h.Apply(path);

        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
    }

    [Fact]
    public void ASharedMod_WithAnInternalEntryPoint_IsRefused()
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        const string id = "tests.internal.shared";
        string path = mods.Write(id, "shared");
        new WrittenAssembly(id).WithEntryPoint(id + ".Hidden", isPublic: false).SaveTo(path);

        PipelineResult result = h.Apply(path);

        ValidationError error = result.Errors.Should().ContainSingle().Subject;
        error.Kind.Should().Be(ValidationErrorKind.SharedModWithEntryPoint);
        error.ModId.Should().Be(id);
        error.Message.Should().Contain($"'{id}.Hidden'");
    }
}
