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
/// takes Contracts alone: what it cannot express, the SDK lacks. A reference that only
/// orders the build brings no type and is free.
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
            ModProjectFiles.RepoRoot(), "mods", "DualFrontier.Mod.Example", "DualFrontier.Mod.Example.csproj");
        File.Exists(csproj).Should().BeTrue($"the example mod project must exist at {csproj}");

        References(csproj).Should().BeEquivalentTo(new[] { "DualFrontier.Contracts" },
            "the reference example mod is Contracts-only; any other project reference "
            + "means the SDK could not express what the mod needs");
    }

    [Fact]
    public void EveryMod_References_AreContractsAndSharedMods_ExceptTheListedDepartures()
    {
        string[] projects = ModProjectFiles.All();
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
        References(Path.Combine(ModProjectFiles.RepoRoot(), file)).Should().BeEmpty();
    }

    [Theory]
    [InlineData("""<ProjectReference Include="..\tools\Tool.csproj" ReferenceOutputAssembly="false" Private="false" />""")]
    [InlineData("""<ProjectReference Include="../Tool.csproj"><ReferenceOutputAssembly>False</ReferenceOutputAssembly></ProjectReference>""")]
    public void ABuildOrderReference_BringsNoAssembly(string item)
    {
        ModProjectFiles.AssemblyReferences(FileWith(item)).Should().BeEmpty();
        ModProjectFiles.BuildOrderReferences(FileWith(item)).Should().Equal("Tool");
    }

    [Theory]
    [InlineData("""<ProjectReference Include="..\Tool.csproj" />""")]
    [InlineData("""<ProjectReference Include="..\Tool.csproj" Private="false" />""")]
    [InlineData("""<ProjectReference Include="..\Tool.csproj" ReferenceOutputAssembly="true" />""")]
    [InlineData("""<ProjectReference Include="..\Tool.csproj" ReferenceOutputAssembly="$(Order)" />""")]
    [InlineData("""<ProjectReference Include="..\Tool.csproj" ReferenceOutputAssembly="false" OutputItemType="Reference" />""")]
    [InlineData("""<ProjectReference Include="..\Tool.csproj"><ReferenceOutputAssembly Condition="'$(A)' == ''">false</ReferenceOutputAssembly></ProjectReference>""")]
    [InlineData("""<ProjectReference Update="..\Tool.csproj" ReferenceOutputAssembly="true" />""")]
    [InlineData("""<Reference Include="Tool, Version=1.0.0.0" ReferenceOutputAssembly="false" />""")]
    public void EveryOtherReference_CountsAsReal(string item)
    {
        ModProjectFiles.AssemblyReferences(FileWith(item)).Should().Equal("Tool");
        ModProjectFiles.BuildOrderReferences(FileWith(item)).Should().BeEmpty();
    }

    private static XDocument FileWith(string item) =>
        XDocument.Parse($"<Project><ItemGroup>{item}</ItemGroup></Project>");

    private static HashSet<string> References(string msbuildFile) =>
        ModProjectFiles.AssemblyReferences(XDocument.Load(msbuildFile));
}
