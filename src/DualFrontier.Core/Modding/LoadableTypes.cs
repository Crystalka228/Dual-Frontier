using System;
using System.Collections.Generic;
using System.Reflection;

namespace DualFrontier.Core.Modding;

/// <summary>
/// The types of an assembly without those that cannot be loaded. A regular mod may hold code for an
/// optional dependency that is absent (MOD_OS_ARCHITECTURE section 2.2, field reference): a type built on
/// it does not load, and the rest of the mod still works. Everything that looks through the assembly of a
/// mod asks here, so that no two of them disagree about what the mod holds.
///
/// <para>
/// A shared mod is the exception. Others compile against its types, so its load fails when an exported one
/// is missing (section 5.3, loader rules).
/// </para>
/// </summary>
internal static class LoadableTypes
{
    internal static IReadOnlyList<Type> Of(Assembly assembly) => Of(assembly, out _);

    /// <param name="assembly">The assembly to look through.</param>
    /// <param name="firstFailure">
    /// Why a type did not load, as text for the author; null when all did.
    /// </param>
    internal static IReadOnlyList<Type> Of(Assembly assembly, out string? firstFailure)
    {
        try
        {
            firstFailure = null;
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            firstFailure = null;
            foreach (Exception? failure in ex.LoaderExceptions)
            {
                if (failure is null) continue;
                firstFailure = ExceptionText.Describe(failure);
                break;
            }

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
}
