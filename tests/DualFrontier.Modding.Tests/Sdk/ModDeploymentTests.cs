using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Sdk;

/// <summary>
/// How a mod gets from its own build to the folders it is loaded from. The rule stands once, in
/// <c>mods/Directory.Build.targets</c>; a project states only that it is loaded at run time.
/// </summary>
public sealed class ModDeploymentTests
{
    private const string ManifestTool = "DualFrontier.Mod.ManifestRewriter";

    [Fact]
    public void EveryMod_SaysThatItIsLoadedAtRunTime_AndCarriesNoTargetOfItsOwn()
    {
        foreach (string csproj in ModProjectFiles.All())
        {
            string mod = Path.GetFileNameWithoutExtension(csproj);
            XDocument project = XDocument.Load(csproj);

            ModProjectFiles.Property(project, "RuntimeMod").Should().Be("true",
                "{0} would otherwise be copied nowhere", mod);
            project.Descendants().Where(e => e.Name.LocalName == "Target").Should().BeEmpty(
                "{0} is copied by mods/Directory.Build.targets, and a second copy rule can disagree with it", mod);
        }
    }

    [Fact]
    public void EveryMod_StandsInTheTestFixtures_AsItsAssemblyAndItsManifest()
    {
        string fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures");

        foreach (string csproj in ModProjectFiles.All())
        {
            string assembly = ModProjectFiles.Property(XDocument.Load(csproj), "AssemblyName")!;
            string folder = Path.Combine(fixtures, assembly);

            Directory.Exists(folder).Should().BeTrue("{0} is loaded from there", assembly);
            Directory.GetFiles(folder).Select(Path.GetFileName).Should().BeEquivalentTo(
                assembly + ".dll", "mod.manifest.json");
        }
    }

    [Fact]
    public void ThisTestProject_NamesEveryMod_AndTheManifestTool()
    {
        // Without the reference the project, built alone, would test the mod of an earlier build or none.
        string csproj = Path.Combine(
            ModProjectFiles.RepoRoot(), "tests", "DualFrontier.Modding.Tests", "DualFrontier.Modding.Tests.csproj");

        ModProjectFiles.BuildOrderReferences(XDocument.Load(csproj)).Should().Contain(
            ModProjectFiles.All().Select(p => Path.GetFileNameWithoutExtension(p)!).Append(ManifestTool));
    }

    [Fact]
    public void TheManifestTool_IsBuiltBeforeTheModsThatNeedIt()
    {
        string targets = Path.Combine(ModProjectFiles.RepoRoot(), "mods", "Directory.Build.targets");

        ModProjectFiles.BuildOrderReferences(XDocument.Load(targets)).Should().Equal(ManifestTool);
    }
}
