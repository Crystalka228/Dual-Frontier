using System;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using Xunit;

namespace DualFrontier.Modding.Tests.Parser;

/// <summary>The schema version of a mod manifest (MOD_OS_ARCHITECTURE section 2, Manifest v3).</summary>
public sealed class ManifestVersionTests
{
    private static string Manifest(string version)
        => $$"""{ "manifestVersion": "{{version}}", "id": "tests.version", "name": "Test", "version": "1.0.0" }""";

    [Fact]
    public void Version3_IsTheOneThatIsRead()
    {
        ManifestParser.Parse(Manifest("3")).ManifestVersion.Should().Be("3");
        new ModManifest().ManifestVersion.Should().Be("3");
    }

    [Theory]
    [InlineData("1")]
    [InlineData("2")]
    [InlineData("4")]
    [InlineData("3.0")]
    public void AnotherVersion_IsRefused_AndBothAreNamed(string version)
    {
        Action parse = () => ManifestParser.Parse(Manifest(version), "mods/x/mod.manifest.json");

        parse.Should().Throw<InvalidOperationException>()
            .WithMessage($"*mods/x/mod.manifest.json*'{version}'; only '3' is accepted*IncompatibleContractsVersion*");
    }
}
