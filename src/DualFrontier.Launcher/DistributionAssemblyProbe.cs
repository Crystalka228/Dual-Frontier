using System;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;

namespace DualFrontier.Launcher;

/// <summary>
/// Resolves assemblies that ship in the distribution root but are absent from the
/// host's dependency file: the engine references no game assembly, and the default
/// context resolves from that file, not by scanning its directory.
///
/// <para>
/// The default context, not a mod's: component types need one identity across every
/// mod, so no mod may load its own copy. A mod's private dependencies are not
/// resolved here; <c>ModLoadContext</c> does not probe the mod directory.
/// </para>
/// </summary>
internal static class DistributionAssemblyProbe
{
    /// <summary>
    /// Registers the probe. The product passes the default context; call once, before
    /// anything that loads content.
    /// </summary>
    /// <param name="distributionRoot">The directory the distribution manifest was found in.</param>
    /// <param name="target">The context whose unresolved requests the probe answers.</param>
    internal static void Install(string distributionRoot, AssemblyLoadContext target)
    {
        ArgumentNullException.ThrowIfNull(distributionRoot);
        ArgumentNullException.ThrowIfNull(target);
        target.Resolving += (context, name) =>
        {
            string? path = PathFor(distributionRoot, name);
            return path is null ? null : context.LoadFromAssemblyPath(path);
        };
    }

    /// <summary>
    /// The file a requested assembly would be loaded from, or <see langword="null"/>
    /// when the distribution does not carry it, so that the runtime reports its own
    /// error. Versions are not matched: the distribution root is built as one.
    /// </summary>
    internal static string? PathFor(string distributionRoot, AssemblyName name)
    {
        if (string.IsNullOrEmpty(name?.Name)) return null;

        // A name with a separator could reach outside the distribution root.
        if (name.Name.Contains(Path.DirectorySeparatorChar) ||
            name.Name.Contains(Path.AltDirectorySeparatorChar))
        {
            return null;
        }

        string candidate = Path.Combine(distributionRoot, name.Name + ".dll");
        return File.Exists(candidate) ? candidate : null;
    }
}
