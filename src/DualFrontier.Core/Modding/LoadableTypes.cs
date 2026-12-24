using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace DualFrontier.Core.Modding;

/// <summary>
/// The types of an assembly without those that cannot be loaded. A regular mod may hold code for an
/// optional dependency that is absent (MOD_OS_ARCHITECTURE section 2.2, field reference): a type built on
/// it does not load, and the rest of the mod still works. Everything that looks through the assembly of a
/// mod asks here, so that no two of them disagree about what the mod holds. Whether the mod may go without
/// the others is the decision of the loader, which asks <see cref="LeftOutOf"/>.
///
/// <para>
/// A shared mod is the exception. Others compile against its types, so its load fails when an exported one
/// is missing (section 5.3, loader rules).
/// </para>
/// </summary>
internal static class LoadableTypes
{
    private const int MaxNamesOfOneReason = 5;

    internal static IReadOnlyList<Type> Of(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            var loaded = new List<Type>(ex.Types.Length);
            foreach (Type? type in ex.Types)
            {
                if (type is not null)
                    loaded.Add(type);
            }
            return loaded;
        }
    }

    /// <summary>Those that code outside of the assembly can name.</summary>
    internal static IReadOnlyList<Type> ExportedOf(Assembly assembly)
    {
        var exported = new List<Type>();
        foreach (Type type in Of(assembly))
        {
            if (type.IsVisible)
                exported.Add(type);
        }
        return exported;
    }

    /// <summary>
    /// The types that did not load, by name, each with what the system says about it, as text for the
    /// author of the mod; null when all did.
    /// </summary>
    /// <param name="assembly">The assembly of a mod.</param>
    /// <param name="image">The bytes it was loaded from.</param>
    internal static string? LeftOutOf(Assembly assembly, byte[] image)
    {
        try
        {
            assembly.GetTypes();
            return null;
        }
        catch (ReflectionTypeLoadException)
        {
            // It does not say which type a failure belongs to, so each type is asked for by itself.
        }

        var namesByReason = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        using var file = new PEReader(new MemoryStream(image));
        MetadataReader metadata = file.GetMetadataReader();
        foreach (TypeDefinitionHandle handle in metadata.TypeDefinitions)
        {
            // The first row is the pseudo-type of the module itself, which is never resolved.
            if (MetadataTokens.GetRowNumber(handle) == 1) continue;

            try
            {
                assembly.ManifestModule.ResolveType(MetadataTokens.GetToken(handle));
            }
            catch (Exception ex)
            {
                string reason = ExceptionText.Describe(ex);
                if (!namesByReason.TryGetValue(reason, out List<string>? names))
                    namesByReason[reason] = names = new List<string>();
                names.Add(NameOf(metadata, handle));
            }
        }

        var parts = new List<string>(namesByReason.Count);
        foreach (KeyValuePair<string, List<string>> entry in namesByReason)
        {
            List<string> names = entry.Value;
            int left = names.Count - MaxNamesOfOneReason;
            if (left > 0)
                names.RemoveRange(MaxNamesOfOneReason, left);
            string named = $"'{string.Join("', '", names)}'";
            parts.Add(left > 0 ? $"{named} and {left} more ({entry.Key})" : $"{named} ({entry.Key})");
        }
        return string.Join("; ", parts);
    }

    private static string NameOf(MetadataReader metadata, TypeDefinitionHandle handle)
    {
        TypeDefinition type = metadata.GetTypeDefinition(handle);
        string name = metadata.GetString(type.Name);
        if (!type.GetDeclaringType().IsNil)
            return $"{NameOf(metadata, type.GetDeclaringType())}+{name}";
        return type.Namespace.IsNil ? name : $"{metadata.GetString(type.Namespace)}.{name}";
    }
}
