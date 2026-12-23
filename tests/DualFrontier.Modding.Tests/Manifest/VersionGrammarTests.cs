using System;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Modding.Tests.Pipeline;
using Xunit;

namespace DualFrontier.Modding.Tests.Manifest;

/// <summary>
/// One grammar for a version, wherever a manifest writes one: <see cref="ContractsVersion.Parse"/> and
/// <see cref="VersionConstraint.Parse"/> accept the same texts behind the caret and refuse the others in the
/// same way, so that a wrong one is reported under the mod that has it.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class VersionGrammarTests
{
    private const string Provider = "tests.version.provider";
    private const string Dependent = "tests.version.dependent";

    [Theory]
    [InlineData("")]
    [InlineData("1.2")]
    [InlineData("1.2.3.4")]
    [InlineData("1..3")]
    [InlineData("1.-2.0")]
    [InlineData("+1.0.0")]
    [InlineData("1. 2.0")]
    [InlineData("1.2.0-beta")]
    [InlineData("v1.2.0")]
    [InlineData("1,000.0.0")]
    [InlineData("99999999999.0.0")]
    public void NeitherReader_AcceptsWhatIsNoVersion(string text)
    {
        ((Action)(() => ContractsVersion.Parse(text))).Should().Throw<FormatException>();
        ((Action)(() => VersionConstraint.Parse(text))).Should().Throw<FormatException>();
        ((Action)(() => VersionConstraint.Parse("^" + text))).Should().Throw<FormatException>();
    }

    [Theory]
    [InlineData("^1.2.3")]
    [InlineData("~1.2.3")]
    public void AVersion_IsNoConstraint(string text)
        => ((Action)(() => ContractsVersion.Parse(text))).Should().Throw<FormatException>()
            .WithMessage($"*'{text}'*prefix*");

    [Theory]
    [InlineData("1.2.3", 1, 2, 3)]
    [InlineData(" 0.10.200 ", 0, 10, 200)]
    public void BothReaders_AcceptAVersion(string text, int major, int minor, int patch)
    {
        var expected = new ContractsVersion(major, minor, patch);

        ContractsVersion.Parse(text).Should().Be(expected);
        VersionConstraint.Parse(text).Floor.Should().Be(expected);
    }

    [Theory]
    [InlineData("1.-2.0")]
    [InlineData("+1.0.0")]
    [InlineData("^1.0.0")]
    public void AModWhoseVersionIsNoVersion_IsNamed_WhenAnotherNeedsIt(string version)
    {
        using var h = new ApplyHarness();
        h.Add(Provider, _ => { }, manifest: new ModManifest { Id = Provider, Name = Provider, Version = version });
        h.Add(Dependent, _ => { }, manifest: new ModManifest
        {
            Id = Dependent, Name = Dependent, Version = "1.0.0",
            Dependencies = [ModDependency.Required(Provider, VersionConstraint.Parse("^1.0.0"))],
        });

        PipelineResult result = h.Apply(Provider, Dependent);

        ValidationError error = result.Errors.Should().ContainSingle().Subject;
        error.ModId.Should().Be(Provider);
        error.Kind.Should().Be(ValidationErrorKind.IncompatibleVersion);
        error.Message.Should().Contain($"'{version}'");
    }

    [Fact]
    public void AModWhoseContractsVersionIsNoVersion_IsNamed()
    {
        using var h = new ApplyHarness();
        h.Add(Dependent, _ => { }, manifest: new ModManifest
        {
            Id = Dependent, Name = Dependent, Version = "1.0.0", RequiresContractsVersion = "2.-1.0",
        });

        ValidationError error = h.Apply(Dependent).Errors.Should().ContainSingle().Subject;

        error.ModId.Should().Be(Dependent);
        error.Kind.Should().Be(ValidationErrorKind.IncompatibleContractsVersion);
    }
}
