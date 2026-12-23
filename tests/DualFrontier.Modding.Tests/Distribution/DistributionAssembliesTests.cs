using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using DualFrontier.Application.Distribution;
using DualFrontier.Modding.Tests.Pipeline;
using Xunit;

namespace DualFrontier.Modding.Tests.Distribution;

/// <summary>
/// Which assemblies the root mods will ask for and not find. The files are written here: the game assemblies
/// themselves belong to the test host, so none of them can be missing in this process.
/// </summary>
public sealed class DistributionAssembliesTests : IDisposable
{
    private readonly TemporaryMods _temporary = new("game");

    private string Root => _temporary.Root;

    public void Dispose() => _temporary.Dispose();

    [Fact]
    public void WhatAnAssemblyOfTheDistributionNeeds_IsAskedForToo()
    {
        string mod = Mod("Df.Test.Mod", "System.Runtime", "DualFrontier.Contracts", "Df.Test.Systems");
        AssemblyFile.Write(Path.Combine(Root, "Df.Test.Systems.dll"), "System.Collections", "Df.Test.Ai");

        DistributionAssemblies.FindMissing(Root, [mod], [])
            .Should().Equal("Df.Test.Ai.dll (needed by Df.Test.Systems)");

        AssemblyFile.Write(Path.Combine(Root, "Df.Test.Ai.dll"), "Df.Test.Systems");
        DistributionAssemblies.FindMissing(Root, [mod], []).Should().BeEmpty();
    }

    [Fact]
    public void AnAssemblyThatTwoModsLack_IsNamedOnce()
        => DistributionAssemblies.FindMissing(
                Root, [Mod("Df.Test.A", "Df.Test.Absent"), Mod("Df.Test.B", "Df.Test.Absent")], [])
            .Should().Equal("Df.Test.Absent.dll (needed by Df.Test.A)");

    [Fact]
    public void ASharedModAnswersForItself_ToOtherModsOnly()
    {
        string shared = Mod("Df.Test.Shared");
        string mod = Mod("Df.Test.Mod", "Df.Test.Shared");
        DistributionAssemblies.FindMissing(Root, [mod], [shared]).Should().BeEmpty();
        DistributionAssemblies.FindMissing(Root, [mod], [])
            .Should().Equal("Df.Test.Shared.dll (needed by Df.Test.Mod)");

        string through = Mod("Df.Test.Through", "Df.Test.Shared", "Df.Test.Game");
        AssemblyFile.Write(Path.Combine(Root, "Df.Test.Game.dll"), "Df.Test.Shared");
        DistributionAssemblies.FindMissing(Root, [through], [shared])
            .Should().Equal(["Df.Test.Shared.dll (needed by Df.Test.Game)"], "the default context knows no mod");
    }

    [Fact]
    public void ASharedMod_IsAskedForWhatItNeeds()
        => DistributionAssemblies.FindMissing(Root, [], [Mod("Df.Test.Shared", "Df.Test.Absent")])
            .Should().Equal("Df.Test.Absent.dll (needed by Df.Test.Shared)");

    [Fact]
    public void AFileThatIsNoAssembly_IsMissingInTheDistribution_AndPassedOverAsAMod()
    {
        string mod = Mod("Df.Test.Mod", "Df.Test.Broken");
        File.WriteAllText(Path.Combine(Root, "Df.Test.Broken.dll"), "cut off");
        string noAssembly = Path.Combine(Root, "noise.dll");
        File.WriteAllText(noAssembly, "cut off");

        DistributionAssemblies.FindMissing(Root, [mod, noAssembly, Path.Combine(Root, "gone.dll")], [])
            .Should().Equal("Df.Test.Broken.dll (needed by Df.Test.Mod)");
    }

    /// <summary>Its metadata is whole, so only the length of the file shows that the end is gone.</summary>
    [Fact]
    public void AnAssemblyThatLostItsEnd_IsUnreadable()
    {
        string mod = Mod("Df.Test.Mod", "Df.Test.Cut");
        string cut = AssemblyFile.Write(Path.Combine(Root, "Df.Test.Cut.dll"));
        DistributionAssemblies.FindMissing(Root, [mod], []).Should().BeEmpty();

        using (FileStream file = File.OpenWrite(cut))
            file.SetLength(file.Length - 1);

        DistributionAssemblies.FindMissing(Root, [mod], []).Should().Equal("Df.Test.Cut.dll (needed by Df.Test.Mod)");
    }

    [Fact]
    public void ASharedModThatCannotBeRead_IsNotLookedForInTheDistributionRoot()
    {
        string shared = Mod("Df.Test.Shared");
        File.WriteAllText(shared, "cut off");

        DistributionAssemblies.FindMissing(Root, [Mod("Df.Test.Mod", "Df.Test.Shared")], [shared])
            .Should().BeEmpty("the pipeline refuses the shared mod by its own path");
    }

    [Fact]
    public void AskingLoadsNothing_AndLetsGoOfTheFiles()
    {
        string mod = Mod("Df.Test.Unloaded", "Df.Test.UnloadedGame");
        string game = AssemblyFile.Write(Path.Combine(Root, "Df.Test.UnloadedGame.dll"));

        DistributionAssemblies.FindMissing(Root, [mod], []).Should().BeEmpty();

        AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetName().Name)
            .Should().NotContain(["Df.Test.Unloaded", "Df.Test.UnloadedGame"]);
        foreach (string file in new[] { mod, game })
        {
            Action alone = () => new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose();
            alone.Should().NotThrow();
        }
    }

    private string Mod(string name, params string[] references)
        => AssemblyFile.Write(
            Path.Combine(Directory.CreateDirectory(Path.Combine(Root, "mods", name)).FullName, name + ".dll"), references);
}
