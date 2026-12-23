using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using DualFrontier.Core.Interop.Marshalling;

namespace DualFrontier.DevBridge;

/// <summary>A registered component type as its number and names, without its <see cref="Type"/>.</summary>
internal readonly record struct NamedComponent(uint Id, string Owner, string Name)
{
    public override string ToString() => $"{Owner}/{Name}";
}

/// <summary>
/// Finds component types by name. The registry knows names and numbers only; a <see cref="Type"/> is
/// looked up for one call and must not be kept (К-L4; MOD_OS_ARCHITECTURE section 9.4, the unload chain).
/// </summary>
internal static class ComponentTypes
{
    /// <summary>All registered types, by rising id.</summary>
    public static List<NamedComponent> All(ComponentTypeRegistry registry)
    {
        var all = new List<NamedComponent>();

        // Ids start at 1 and may have gaps, so the count says when to stop. It is read anew each time,
        // because a mod that leaves meanwhile takes a row with it.
        for (uint id = 1; all.Count < registry.Count; id++)
        {
            if (registry.Lookup(id) is { } identity)
                all.Add(new NamedComponent(id, identity.Owner, identity.TypeFullName));
        }
        return all;
    }

    /// <summary>
    /// The types with that full name, or, when there is none, those whose name ends with it after a dot
    /// or, for a nested type, a plus sign.
    /// </summary>
    public static List<NamedComponent> Named(ComponentTypeRegistry registry, string name)
    {
        var exact = new List<NamedComponent>();
        var ending = new List<NamedComponent>();
        if (name.Length == 0)
            return exact;

        foreach (NamedComponent component in All(registry))
        {
            if (component.Name == name)
                exact.Add(component);
            else if (component.Name.EndsWith(name, StringComparison.Ordinal)
                     && component.Name[^(name.Length + 1)] is '.' or '+')
                ending.Add(component);
        }
        return exact.Count > 0 ? exact : ending;
    }

    /// <summary>
    /// The loaded type behind a component. False when its mod has been unloaded: the row of the
    /// registry stays then, and so does the data.
    /// </summary>
    public static bool TryFindLoaded(
        ComponentTypeRegistry registry, NamedComponent component, [NotNullWhen(true)] out Type? type)
    {
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            type = assembly.GetType(component.Name, throwOnError: false);

            // Two mods can each have a type of this name, so the number decides.
            if (type is not null && registry.TryGetCachedId(type, out uint id) && id == component.Id)
                return true;
        }
        type = null;
        return false;
    }
}
