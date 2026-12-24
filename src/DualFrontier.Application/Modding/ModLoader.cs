using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using DualFrontier.Contracts.Modding;
using DualFrontier.Contracts.Sdk;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Modding;

namespace DualFrontier.Application.Modding;

/// <summary>
/// Loads mod assemblies and holds what it loaded, by mod id. A regular mod gets a collectible
/// <see cref="ModLoadContext"/> of its own, so it can be unloaded without a restart. The shared mods
/// live together in one <see cref="SharedModLoadContext"/> that never unloads
/// (MOD_OS_ARCHITECTURE section 1.2, load graph invariants).
/// </summary>
public sealed class ModLoader
{
    private readonly Dictionary<string, LoadedMod> _loaded = new();
    private readonly Dictionary<string, LoadedSharedMod> _sharedLoaded = new();
    private ModFaultHandler? _faultHandler;

    /// <summary>
    /// Installs the receiver of <see cref="HandleModFault"/>. Without one, or with null, reports are
    /// dropped.
    /// </summary>
    internal void SetFaultHandler(ModFaultHandler? handler)
    {
        _faultHandler = handler;
    }

    /// <summary><see cref="LoadRegularMod"/> for a mod that uses no shared mod.</summary>
    internal LoadedMod LoadMod(string path) => LoadRegularMod(path, sharedAlc: null);

    /// <summary>
    /// Loads the assembly of a regular mod and constructs its <see cref="IMod"/>. It does not call
    /// <c>Initialize</c>: the pipeline does, once the whole batch has been validated.
    /// </summary>
    /// <param name="path">Mod directory with the manifest and the assembly.</param>
    /// <param name="sharedAlc">
    /// Resolves the types of shared mods; null when the mod uses none.
    /// </param>
    /// <param name="absentOptional">
    /// The optional dependencies of the mod that are not there. Only a mod that has one may go without
    /// some of its types (MOD_OS_ARCHITECTURE section 5.3, loader rules).
    /// </param>
    /// <exception cref="TypeLoadException">Types do not load, and no optional dependency is absent.</exception>
    internal LoadedMod LoadRegularMod(
        string path, SharedModLoadContext? sharedAlc, IReadOnlyList<string>? absentOptional = null)
    {
        if (path is null) throw new ArgumentNullException(nameof(path));
        if (!Directory.Exists(path))
            throw new DirectoryNotFoundException($"Mod directory not found: {path}");

        ModManifest manifest = ReadManifestFromDirectory(path);
        if (_loaded.ContainsKey(manifest.Id))
            throw new InvalidOperationException(
                $"Mod '{manifest.Id}' is already loaded.");

        var context = new ModLoadContext(manifest.Id, sharedAlc);

        string assemblyPath = AssemblyPathOf(path, manifest);
        string assemblyName = Path.GetFileName(assemblyPath);
        if (!File.Exists(assemblyPath))
            throw new FileNotFoundException(
                $"Mod '{manifest.Id}' entry assembly not found: {assemblyPath}");

        ModAssemblyFile file = ModAssemblyFile.Read(assemblyPath);
        Assembly asm = file.LoadInto(context);

        string? leftOut = LoadableTypes.LeftOutOf(asm, file.Image);
        if (leftOut is not null && absentOptional is not { Count: > 0 })
            throw new TypeLoadException(
                $"Mod '{manifest.Id}' has types in '{assemblyPath}' that do not load: {leftOut}");

        IReadOnlyList<Type> types = LoadableTypes.Of(asm);
        Type? modType = ResolveModType(asm, types, manifest);
        if (modType is null)
            throw new InvalidOperationException(
                $"Mod '{manifest.Id}' assembly '{assemblyName}' does not contain an IMod implementation" +
                (leftOut is null ? "." : $", or it did not load: {leftOut}"));

        IMod instance = (IMod)Activator.CreateInstance(modType)!;
        IReadOnlyList<Type> declared = SystemTypesAmong(types);

        var loaded = new LoadedMod(manifest.Id, manifest, instance, context, declared) { LeftOutTypes = leftOut };
        _loaded[manifest.Id] = loaded;
        return loaded;
    }

    /// <summary>
    /// Loads the assembly of a shared mod into the shared context. Whether the mod is allowed to be
    /// a shared one is judged after the load, by <see cref="ContractValidator"/>
    /// (MOD_OS_ARCHITECTURE section 5.3, loader rules).
    /// </summary>
    /// <param name="path">Mod directory with the manifest and the assembly.</param>
    /// <param name="sharedAlc">
    /// The one shared context of the pipeline. A second one would give each type a second identity.
    /// </param>
    internal LoadedSharedMod LoadSharedMod(string path, SharedModLoadContext sharedAlc)
    {
        if (path is null) throw new ArgumentNullException(nameof(path));
        if (sharedAlc is null) throw new ArgumentNullException(nameof(sharedAlc));
        if (!Directory.Exists(path))
            throw new DirectoryNotFoundException($"Mod directory not found: {path}");

        ModManifest manifest = ReadManifestFromDirectory(path);

        // A fault of the caller and not of the mod's author: the pipeline chooses the method by
        // the kind.
        if (manifest.Kind != ModKind.Shared)
            throw new InvalidOperationException(
                $"Mod '{manifest.Id}' at '{path}' is not declared as 'shared' " +
                $"(kind={manifest.Kind}); shared mods are required for LoadSharedMod.");

        if (_sharedLoaded.ContainsKey(manifest.Id))
            throw new InvalidOperationException(
                $"Shared mod '{manifest.Id}' is already loaded.");

        string assemblyPath = AssemblyPathOf(path, manifest);
        if (!File.Exists(assemblyPath))
            throw new FileNotFoundException(
                $"Shared mod '{manifest.Id}' assembly not found: {assemblyPath}");

        ModAssemblyFile file = ModAssemblyFile.Read(assemblyPath);
        Assembly asm = sharedAlc.LoadSharedAssembly(file);

        // It throws when one of them does not load. That is wanted: other mods compile against these
        // types, so a part of them is of no use (MOD_OS_ARCHITECTURE section 5.3, loader rules).
        Type[] exported = asm.GetExportedTypes();

        var loaded = new LoadedSharedMod(manifest.Id, manifest, sharedAlc, asm, exported) { AssemblyPath = file.Path };
        _sharedLoaded[manifest.Id] = loaded;
        return loaded;
    }

    private static List<Type> SystemTypesAmong(IReadOnlyList<Type> types)
    {
        var result = new List<Type>();
        foreach (Type type in types)
        {
            if (IsSystemType(type))
                result.Add(type);
        }
        return result;
    }

    /// <summary>
    /// Whether a mod can register the type as a system. Both kinds count, because both reach the
    /// scheduler and so have to reach the validator.
    /// </summary>
    internal static bool IsSystemType(Type type)
        => !type.IsAbstract
            && (typeof(SystemBase).IsAssignableFrom(type) || typeof(ISimulationSystem).IsAssignableFrom(type));

    /// <summary>
    /// Step 6 of the unload chain (MOD_OS_ARCHITECTURE section 9.4, the unload chain): calls
    /// <c>IMod.Unload</c> and starts the unload of the context. What the mod registered with the host
    /// is the caller's to remove, before this call. An unknown id does nothing.
    /// </summary>
    /// <param name="id">Identifier from <see cref="ModManifest.Id"/>.</param>
    public void UnloadMod(string id)
    {
        if (id is null) throw new ArgumentNullException(nameof(id));

        if (!_loaded.TryGetValue(id, out LoadedMod? mod))
            return;

        try
        {
            mod.Instance.Unload();
        }
        catch
        {
            // A mod that fails to clean up after itself still has to go.
        }

        // Before the context: a handler of its Unloading event can throw, and a mod that stayed in
        // the table would keep its id taken for the rest of the session.
        _loaded.Remove(id);
        mod.Context.Unload();
    }

    /// <summary>The ids of the regular mods the loader holds, active or not.</summary>
    public IReadOnlyList<string> GetLoaded()
    {
        var ids = new List<string>(_loaded.Count);
        foreach (string id in _loaded.Keys)
            ids.Add(id);
        return ids;
    }

    /// <summary>The regular mod with this id, or null when the loader holds none.</summary>
    internal LoadedMod? TryGetLoaded(string id)
    {
        _loaded.TryGetValue(id, out LoadedMod? mod);
        return mod;
    }

    /// <summary>
    /// The shared mod with this id, or null. It is here from its load to the end of the session,
    /// even when the batch that loaded it was refused.
    /// </summary>
    internal LoadedSharedMod? TryGetLoadedShared(string id)
    {
        _sharedLoaded.TryGetValue(id, out LoadedSharedMod? mod);
        return mod;
    }

    /// <summary>Test seam: takes in a mod that was built in memory.</summary>
    internal void RegisterLoaded(LoadedMod mod)
    {
        if (mod is null) throw new ArgumentNullException(nameof(mod));
        if (_loaded.ContainsKey(mod.ModId))
            throw new InvalidOperationException(
                $"Mod '{mod.ModId}' is already registered.");
        _loaded[mod.ModId] = mod;
    }

    /// <summary>
    /// Called with the id of the mod after <see cref="HandleModFault"/> has recorded a fault of a mod that is
    /// loaded, on the thread of the caller. Such a fault passes the scheduler by, so whoever keeps the health of the session hears of it here.
    /// </summary>
    internal Action<string>? OnModFaultReported { get; set; }

    /// <summary>
    /// Reports a fault of a mod to the installed handler, so that the next <c>Apply</c> unloads the
    /// mod. Unlike a fault that the scheduler contains, it does not stop the mod's systems until
    /// then (MOD_OS_ARCHITECTURE section 9.5, the fault path).
    /// </summary>
    public void HandleModFault(string modId, ModIsolationException exception)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        if (exception is null) throw new ArgumentNullException(nameof(exception));

        bool isLoaded = _faultHandler?.ReportFault(
            ModFaultReport.Of(modId, system: null, ModActivity.Other, eventType: null, exception)) ?? true;
        if (isLoaded)
            OnModFaultReported?.Invoke(modId);
    }

    /// <summary>
    /// Parses the <c>mod.manifest.json</c> of a mod directory. It loads no assembly, so the pipeline
    /// can judge a batch by its manifests first.
    /// </summary>
    internal static ModManifest ReadManifestFromDirectory(string path)
    {
        string manifestPath = Path.Combine(path, "mod.manifest.json");
        if (!File.Exists(manifestPath))
            throw new FileNotFoundException(
                $"mod.manifest.json not found in '{path}'.", manifestPath);

        string json = File.ReadAllText(manifestPath);
        return ManifestParser.Parse(json, manifestPath);
    }

    /// <summary>The assembly file of a mod: what its manifest names, else its id.</summary>
    internal static string AssemblyPathOf(string path, ModManifest manifest)
        => Path.Combine(path, string.IsNullOrWhiteSpace(manifest.EntryAssembly)
            ? manifest.Id + ".dll"
            : manifest.EntryAssembly);

    private static Type? ResolveModType(Assembly asm, IReadOnlyList<Type> types, ModManifest manifest)
    {
        if (!string.IsNullOrWhiteSpace(manifest.EntryType))
            return asm.GetType(manifest.EntryType, throwOnError: false, ignoreCase: false);

        Type? found = null;
        foreach (Type t in types)
        {
            if (t.IsAbstract) continue;
            if (!typeof(IMod).IsAssignableFrom(t)) continue;
            if (found is not null)
                throw new InvalidOperationException(
                    $"Mod assembly '{asm.FullName}' contains multiple IMod implementations. " +
                    "Specify entryType in the manifest.");
            found = t;
        }
        return found;
    }
}
