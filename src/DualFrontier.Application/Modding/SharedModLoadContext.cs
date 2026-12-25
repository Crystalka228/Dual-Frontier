using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.Loader;

namespace DualFrontier.Application.Modding;

/// <summary>
/// The one <see cref="AssemblyLoadContext"/> of a session for the assemblies of all its shared mods. Several regular
/// mods that name a type of a shared mod must get the same <c>Type</c> for it, so each <see cref="ModLoadContext"/>
/// asks this context first (MOD_OS_ARCHITECTURE section 5.2, the shared ALC).
///
/// <para>
/// Nothing leaves it while the session runs. It ends with the session, by <see cref="Release"/>: a process runs scene
/// after scene, and the runtime keeps a context that is not collectible for ever.
/// </para>
/// </summary>
internal sealed class SharedModLoadContext : AssemblyLoadContext
{
    private readonly Dictionary<string, Assembly> _assemblies = new(StringComparer.Ordinal);

    /// <summary>Creates the context of a new session, with nothing in it.</summary>
    public SharedModLoadContext()
        : base("shared", isCollectible: true)
    {
    }

    /// <summary>
    /// Loads a shared mod assembly into this context and indexes it by simple
    /// name. Subsequent
    /// <see cref="TryGetCachedAssembly"/> calls return the cached instance,
    /// which is how regular <see cref="ModLoadContext"/>s preserve type
    /// identity across mods.
    /// </summary>
    /// <param name="file">The assembly file of a shared mod.</param>
    /// <returns>The loaded assembly.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="file"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// When an assembly with the same simple name has already been loaded
    /// into the shared ALC, also one of an earlier version or of a mod that
    /// was refused then: nothing leaves this context before the session ends.
    /// </exception>
    public Assembly LoadSharedAssembly(ModAssemblyFile file)
    {
        if (file is null) throw new ArgumentNullException(nameof(file));

        // Before the load, which would answer a second version of a name with a text of its own.
        if (file.ReadSimpleName() is { } simpleName && _assemblies.ContainsKey(simpleName))
            throw new InvalidOperationException(
                $"Shared assembly '{simpleName}' is already loaded and stays so until the game is restarted.");

        Assembly asm = file.LoadInto(this);
        _assemblies[asm.GetName().Name!] = asm;
        return asm;
    }

    /// <summary>
    /// Gives the context back at the end of the session. The runtime frees it as soon as nothing refers to one of its
    /// types, and the table would refer to all of them, so it is emptied first.
    /// </summary>
    internal void Release()
    {
        _assemblies.Clear();
        Unload();
    }

    /// <summary>
    /// Resolves an assembly previously loaded through
    /// <see cref="LoadSharedAssembly"/> by its simple name.
    /// Used by <see cref="ModLoadContext"/> to delegate cross-mod type
    /// references to the shared ALC.
    /// </summary>
    internal bool TryGetCachedAssembly(string simpleName, [NotNullWhen(true)] out Assembly? assembly)
    {
        return _assemblies.TryGetValue(simpleName, out assembly);
    }

    /// <summary>
    /// Resolves a dependency by consulting the shared cache. Anything not
    /// owned by this context — notably <c>DualFrontier.Contracts</c> — is
    /// left to the runtime by returning <see langword="null"/> so that the
    /// default ALC can satisfy the load.
    /// </summary>
    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (assemblyName?.Name is { } simpleName &&
            _assemblies.TryGetValue(simpleName, out Assembly? cached))
        {
            return cached;
        }
        return null;
    }
}
