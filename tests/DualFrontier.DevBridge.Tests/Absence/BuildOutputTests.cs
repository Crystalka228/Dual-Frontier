using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using AwesomeAssertions;

namespace DualFrontier.DevBridge.Tests.Absence;

/// <summary>
/// What a normal build puts beside the Launcher has nothing of the development bridge in it
/// (IDENTITY_AND_ABI_CONTRACT section 3.7).
/// </summary>
public sealed class BuildOutputTests
{
    [NormalBuildFact]
    public void NoFileOfTheOutput_IsNamedAfterTheBridge()
    {
        Directory.GetFiles(RepositoryFiles.LauncherOutput, "*", SearchOption.AllDirectories)
            .Select(Path.GetFileName)
            .Should().Contain("DualFrontier.Launcher.dll")
            .And.NotContain(name => name!.Contains("DevBridge", StringComparison.OrdinalIgnoreCase));
        File.ReadAllText(Path.Combine(RepositoryFiles.LauncherOutput, "DualFrontier.Launcher.deps.json"))
            .Should().NotContain("DevBridge");
    }

    [NormalBuildFact]
    public void TheLauncher_NeitherReferencesTheBridgeNorHoldsAPartOfIt()
    {
        List<string> names = NamesIn("DualFrontier.Launcher.dll");

        names.Should().Contain("LauncherRenderer")
            .And.NotContain(name => name.Contains("DevBridge", StringComparison.OrdinalIgnoreCase));
        Holds("DualFrontier.Launcher.dll", Encoding.Unicode, "--dev-bridge").Should().BeFalse("it takes no such flag");
    }

    [NormalBuildFact]
    public void TheApplication_DoesNotOpenItsInternalsToTheBridge()
    {
        const string Application = "DualFrontier.Application.dll";

        Holds(Application, Encoding.UTF8, "DualFrontier.Modding.Tests").Should().BeTrue("its grants are searched");
        Holds(Application, Encoding.UTF8, "DualFrontier.DevBridge").Should().BeFalse("no grant names the bridge");
    }

    [NormalBuildFact]
    public void TheNativeLibrary_DoesNotExportTheProvider()
    {
        string library = OperatingSystem.IsWindows() ? "DualFrontier.Core.Native.dll" : "DualFrontier.Core.Native.so";

        Holds(library, Encoding.ASCII, "df_abi_version").Should().BeTrue("its exports are searched");
        Holds(library, Encoding.ASCII, "df_devbridge").Should().BeFalse("no export belongs to the bridge");
    }

    private static bool Holds(string file, Encoding encoding, string text)
        => File.ReadAllBytes(Path.Combine(RepositoryFiles.LauncherOutput, file)).AsSpan()
            .IndexOf(encoding.GetBytes(text)) >= 0;

    /// <summary>Every name the metadata of an assembly holds for a type, a member or another assembly.</summary>
    private static List<string> NamesIn(string file)
    {
        using var image = new PEReader(File.OpenRead(Path.Combine(RepositoryFiles.LauncherOutput, file)));
        MetadataReader metadata = image.GetMetadataReader();
        var names = new List<string>();
        foreach (AssemblyReferenceHandle handle in metadata.AssemblyReferences)
            names.Add(metadata.GetString(metadata.GetAssemblyReference(handle).Name));
        foreach (TypeDefinitionHandle handle in metadata.TypeDefinitions)
            names.Add(metadata.GetString(metadata.GetTypeDefinition(handle).Name));
        foreach (TypeReferenceHandle handle in metadata.TypeReferences)
            names.Add(metadata.GetString(metadata.GetTypeReference(handle).Name));
        foreach (MethodDefinitionHandle handle in metadata.MethodDefinitions)
            names.Add(metadata.GetString(metadata.GetMethodDefinition(handle).Name));
        return names;
    }
}
