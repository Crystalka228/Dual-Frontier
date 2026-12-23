using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Sdk;

/// <summary>
/// Mods compile against <c>DualFrontier.Contracts</c> (KERNEL_ARCHITECTURE section 4,
/// Rule 4), plus the shared mods that carry types between mods. The reference mod
/// takes Contracts alone: what it cannot express, the SDK lacks.
/// </summary>
public sealed class ExampleModReferenceRatchetTests
{
    private static readonly string[] AllowedForEveryMod =
    {
        "DualFrontier.Contracts",
        "DualFrontier.Mod.Vanilla.Core",
        "DualFrontier.Mod.Weather.Contracts",
    };

    // The departures from the rule. A mod's list may shrink; it is not extended.
    private static readonly Dictionary<string, string[]> Departures = new(StringComparer.Ordinal)
    {
        ["DualFrontier.Mod.Vanilla.Scenario"] = new[]
        {
            "DualFrontier.AI", "DualFrontier.Components", "DualFrontier.Systems",
        },
    };

    [Fact]
    public void ExampleMod_ProjectReferences_AreContractsOnly()
    {
        string csproj = Path.Combine(
            RepoRoot(), "mods", "DualFrontier.Mod.Example", "DualFrontier.Mod.Example.csproj");
        File.Exists(csproj).Should().BeTrue($"the example mod project must exist at {csproj}");

        References(csproj).Should().BeEquivalentTo(new[] { "DualFrontier.Contracts" },
            "the reference example mod is Contracts-only; any other project reference "
            + "means the SDK could not express what the mod needs");
    }

    [Fact]
    public void EveryMod_References_AreContractsAndSharedMods_ExceptTheListedDepartures()
    {
        string[] projects = Directory.GetFiles(
            Path.Combine(RepoRoot(), "mods"), "*.csproj", SearchOption.AllDirectories);
        projects.Select(Path.GetFileNameWithoutExtension).Should().Contain(Departures.Keys,
            "a departure that names no project would leave that project unread");

        foreach (string csproj in projects)
        {
            string mod = Path.GetFileNameWithoutExtension(csproj);
            string[] expected = Departures.TryGetValue(mod, out string[]? listed)
                ? listed
                : Array.Empty<string>();

            References(csproj).Except(AllowedForEveryMod).Should().BeEquivalentTo(expected,
                "{0} may reference Contracts and the shared mods; a departure that is gone "
                + "is removed from the list", mod);
        }
    }

    [Theory]
    [InlineData("Directory.Build.props")]
    [InlineData("mods/Directory.Build.targets")]
    public void SharedBuildFiles_AddNoReferenceToAMod(string file)
    {
        // A reference inherited from here would not appear in any mod's project file.
        References(Path.Combine(RepoRoot(), file)).Should().BeEmpty();
    }

    private static HashSet<string> References(string msbuildFile) =>
        XDocument.Load(msbuildFile).Descendants()
            .Where(e => e.Name.LocalName is "ProjectReference" or "Reference")
            // One Include may carry a semicolon-separated list of items.
            .SelectMany(e => ((string?)e.Attribute("Include") ?? "").Split(
                ';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Select(v => v.Replace('\\', '/'))
            .Select(v => v.EndsWith(".csproj", StringComparison.Ordinal)
                ? Path.GetFileNameWithoutExtension(v)
                : v.Split(',')[0])
            .ToHashSet(StringComparer.Ordinal);

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DualFrontier.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("repo root (DualFrontier.sln) not found");
    }
}
