using System;
using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace DualFrontier.Modding.Tests.Distribution;

/// <summary>Writes an assembly without code: a name, and the names it references.</summary>
internal static class AssemblyFile
{
    /// <summary>The assembly is named after the file.</summary>
    internal static string Write(string path, params string[] references)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        var version = new Version(1, 0, 0, 0);
        var metadata = new MetadataBuilder();
        metadata.AddModule(0, metadata.GetOrAddString(name + ".dll"), metadata.GetOrAddGuid(Guid.NewGuid()), default, default);
        metadata.AddAssembly(metadata.GetOrAddString(name), version, default, default, default, AssemblyHashAlgorithm.None);
        metadata.AddTypeDefinition(
            default, default, metadata.GetOrAddString("<Module>"), default,
            MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
        foreach (string reference in references)
            metadata.AddAssemblyReference(metadata.GetOrAddString(reference), version, default, default, default, default);

        var image = new BlobBuilder();
        new ManagedPEBuilder(
            new PEHeaderBuilder(imageCharacteristics: Characteristics.ExecutableImage | Characteristics.Dll),
            new MetadataRootBuilder(metadata), new BlobBuilder()).Serialize(image);
        File.WriteAllBytes(path, image.ToArray());
        return path;
    }
}
