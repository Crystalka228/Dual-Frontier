using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Distribution.Tests;

/// <summary>
/// The root mods stand in two lists: the engine loads those of game.manifest.json, and the distribution project
/// puts those it references into the folder. A mod in only one of them is a game that does not start, or a mod
/// that is shipped and never loaded. What is meant to wait for the player says so.
/// </summary>
public sealed class RootModListTests
{
    [Fact]
    public void TheProjectAndTheGameManifest_NameTheSameRootMods()
    {
        using JsonDocument game = JsonDocument.Parse(File.ReadAllText(RepositoryFiles.GameManifest));
        List<string> loaded = game.RootElement.GetProperty("rootMods").EnumerateArray()
            .Select(id => id.GetString()!)
            .ToList();

        List<string> shipped = References()
            .Where(reference => (string?)reference.Attribute("RootMod") == "true")
            .Select(ModId)
            .ToList();

        shipped.Should().BeEquivalentTo(loaded).And.OnlyHaveUniqueItems();
    }

    /// <summary>
    /// They are found in the folder and wait for the player. One in both lists would start with the game, and one
    /// without a mark would be asked for the files of a Launcher.
    /// </summary>
    [Fact]
    public void TheOtherModsOfTheProject_AreOptional_AndNoRootMods()
    {
        List<XElement> mods = References()
            .Where(reference => ((string)reference.Attribute("Include")!).Contains(@"\mods\", StringComparison.Ordinal))
            .ToList();

        mods.Where(reference => (string?)reference.Attribute("RootMod") != "true").Should()
            .OnlyContain(reference => (string?)reference.Attribute("OptionalMod") == "true");
        mods.Where(reference => (string?)reference.Attribute("OptionalMod") == "true").Select(ModId).Should()
            .Equal("dualfrontier.weather.contracts", "dualfrontier.weather");
        mods.Should().OnlyContain(reference =>
            reference.Attribute("RootMod") == null || reference.Attribute("OptionalMod") == null);
    }

    [Fact]
    public void EveryReference_IsForTheBuildOrderOnly()
    {
        // Any other kind brings the files of the referenced project into this one, past the list of what is shipped.
        References().Should().NotBeEmpty().And.OnlyContain(reference =>
            (string?)reference.Attribute("ReferenceOutputAssembly") == "false"
            && (string?)reference.Attribute("Private") == "false");
    }

    private static List<XElement> References()
        => XDocument.Load(RepositoryFiles.DistributionProject).Descendants("ProjectReference").ToList();

    /// <summary>The id that the referenced mod gives itself in its own manifest.</summary>
    private static string ModId(XElement reference)
    {
        string project = Path.Combine(
            Path.GetDirectoryName(RepositoryFiles.DistributionProject)!,
            ((string)reference.Attribute("Include")!).Replace('\\', Path.DirectorySeparatorChar));
        string manifest = Path.Combine(Path.GetDirectoryName(project)!, "mod.manifest.json");
        using JsonDocument mod = JsonDocument.Parse(File.ReadAllText(manifest));
        return mod.RootElement.GetProperty("id").GetString()!;
    }
}
