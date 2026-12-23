using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Modding.Tests.Pipeline;
using Xunit;

namespace DualFrontier.Modding.Tests.Menu;

/// <summary>
/// <see cref="DefaultModDiscoverer"/> offers what can be loaded and names what cannot: a manifest that
/// cannot be read, and an id that more than one directory declares.
/// </summary>
public sealed class DefaultModDiscovererTests
{
    [Fact]
    public void Discover_OnNonexistentRoot_ReturnsEmpty()
    {
        using var mods = new TemporaryMods();

        ModDiscovery result = new DefaultModDiscoverer(Path.Combine(mods.Root, "absent")).Discover();

        result.Mods.Should().BeEmpty("a game without mods has no such directory, and that is no error");
        result.Problems.Should().BeEmpty();
    }

    [Fact]
    public void Discover_SkipsDirectoriesWithoutManifest()
    {
        using var mods = new TemporaryMods();
        Directory.CreateDirectory(Path.Combine(mods.Root, "no-manifest-here"));

        ModDiscovery result = new DefaultModDiscoverer(mods.Root).Discover();

        result.Mods.Should().BeEmpty();
        result.Problems.Should().BeEmpty("a directory without a manifest is no mod");
    }

    [Fact]
    public void Discover_OnValidFixtureRoot_ReturnsParsedManifests()
    {
        using var mods = new TemporaryMods();
        string directory = mods.Write("tests.disc.minimal", "shared");

        ModDiscovery result = new DefaultModDiscoverer(mods.Root).Discover();

        DiscoveredModInfo mod = result.Mods.Should().ContainSingle().Subject;
        mod.Path.Should().Be(directory);
        mod.Manifest.Id.Should().Be("tests.disc.minimal");
        mod.Manifest.Version.Should().Be("1.0.0");
        result.Problems.Should().BeEmpty();
    }

    [Fact]
    public void Discover_HandlesInvalidManifestGracefully_SkipsBrokenButReturnsValid()
    {
        using var mods = new TemporaryMods();
        mods.Write("tests.disc.good", "regular");
        string broken = Directory.CreateDirectory(Path.Combine(mods.Root, "broken.mod")).FullName;
        File.WriteAllText(Path.Combine(broken, "mod.manifest.json"), "{ this is not valid JSON");

        ModDiscovery result = new DefaultModDiscoverer(mods.Root).Discover();

        result.Mods.Should().ContainSingle().Which.Manifest.Id.Should().Be("tests.disc.good");
        ModDiscoveryProblem problem = result.Problems.Should().ContainSingle().Subject;
        problem.Paths.Should().Equal(broken);
        problem.RepeatedId.Should().BeNull();
        problem.Message.Should().Contain(broken).And.Contain("Failed to parse mod manifest");
    }

    [Fact]
    public void Discover_OffersNoneOfTheModsThatShareAnId_AndNamesAllTheirDirectories()
    {
        using var mods = new TemporaryMods();
        string[] twins =
        [
            WriteAs(mods, "copy-a", "tests.disc.twin"),
            WriteAs(mods, "copy-b", "tests.disc.twin"),
            WriteAs(mods, "copy-c", "tests.disc.twin"),
        ];
        mods.Write("tests.disc.good", "regular");

        ModDiscovery result = new DefaultModDiscoverer(mods.Root).Discover();

        result.Mods.Select(mod => mod.Manifest.Id).Should().Equal("tests.disc.good");
        ModDiscoveryProblem problem = result.Problems.Should().ContainSingle().Subject;
        problem.RepeatedId.Should().Be("tests.disc.twin");
        problem.Paths.Should().BeEquivalentTo(twins);
        problem.Message.Should().ContainAll(twins);
        result.RepetitionOf("tests.disc.twin").Should().BeSameAs(problem);
        result.RepetitionOf("tests.disc.good").Should().BeNull();
    }

    private static string WriteAs(TemporaryMods mods, string directoryName, string id)
    {
        string directory = Path.Combine(mods.Root, directoryName);
        Directory.Move(mods.Write(id, "regular"), directory);
        return directory;
    }
}
