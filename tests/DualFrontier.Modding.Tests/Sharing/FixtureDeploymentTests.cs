using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using AwesomeAssertions;
using DualFrontier.Modding.Tests.Sdk;
using Xunit;

namespace DualFrontier.Modding.Tests.Sharing;

/// <summary>
/// The fixture mods stand under <c>Fixtures/</c> before a test loads one (TESTING_STRATEGY section 3.8,
/// meta). One that is missing is named here, instead of failing somewhere inside a load.
/// </summary>
public sealed class FixtureDeploymentTests
{
    private const string Prefix = "Fixture.";

    // Its own test builds it, in both configurations, and reads it where the build puts it.
    private const string BuiltByItsTest = "Fixture.VanillaMod_HotReloadOverride";

    [Fact]
    public void AllReferencedFixtures_DeployedUnderFixturesRoot()
    {
        string tests = Path.Combine(Repository.Root, "tests");
        string[] referenced = ModProjectFiles
            .BuildOrderReferences(XDocument.Load(
                Path.Combine(tests, "DualFrontier.Modding.Tests", "DualFrontier.Modding.Tests.csproj")))
            .Where(name => name.StartsWith(Prefix, StringComparison.Ordinal))
            .ToArray();

        Directory.GetDirectories(tests, Prefix + "*").Select(directory => Path.GetFileName(directory)!)
            .Where(name => name != BuiltByItsTest && File.Exists(Path.Combine(tests, name, name + ".csproj")))
            .Should().BeEquivalentTo(referenced,
                "without a reference this project, built alone, tests the fixture of an earlier build or none");

        string[] missing = referenced
            .Select(name => ModProjectFiles.Property(
                XDocument.Load(Path.Combine(tests, name, name + ".csproj")), "AssemblyName")!)
            .SelectMany(assembly => new[]
            {
                Path.Combine(TestModPaths.Of(assembly), assembly + ".dll"),
                Path.Combine(TestModPaths.Of(assembly), "mod.manifest.json"),
            })
            .Where(file => !File.Exists(file))
            .ToArray();

        missing.Should().BeEmpty(
            "a fixture that is not in DualFrontier.sln is built by a solution build in the wrong "
            + "configuration, and then its files lie elsewhere (TESTING_STRATEGY section 2.3, fixture mods)");
    }
}
