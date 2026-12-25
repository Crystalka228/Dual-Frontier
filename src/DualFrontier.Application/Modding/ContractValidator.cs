using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Loader;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Modding;

namespace DualFrontier.Application.Modding;

/// <summary>
/// Checks a loaded batch before any of its code is initialized, and reports each fault under the mod that
/// has it. The phases are named by letter in MOD_OS_ARCHITECTURE section 2.3 (parse time versus
/// batch time). What the manifests show is judged by <see cref="ManifestRules"/>, here once more because a
/// file can change before it is loaded.
///
/// <para>
/// A batch is judged together with the mods that are already active: they provide dependencies and
/// capabilities, and they hold writes and replacements the batch can conflict with. They passed
/// these checks when they were loaded, so nothing is reported that does not involve the batch.
/// </para>
///
/// <para>It never throws for a fault of a mod; the pipeline decides what a report means.</para>
/// </summary>
internal sealed class ContractValidator
{
    // Not a legal mod id, so it cannot collide with one.
    private const string CoreOwner = "<core>";

    /// <summary>
    /// Runs every phase and returns the report. A system without
    /// <see cref="SystemAccessAttribute"/> is passed over: its registration fails with a clearer
    /// message.
    /// </summary>
    /// <param name="mods">Regular mods of the batch.</param>
    /// <param name="coreSystems">Core systems the batch will share the graph with.</param>
    /// <param name="kernelCapabilities">
    /// The capability ledger. Without it the two capability phases do not run.
    /// </param>
    /// <param name="sharedMods">
    /// Shared mods of the batch. Without it the compliance phase does not run.
    /// </param>
    /// <param name="activeMods">Regular mods that are already active.</param>
    /// <param name="activeSharedMods">Shared mods that are already active.</param>
    public ValidationReport Validate(
        IReadOnlyList<LoadedMod> mods,
        IReadOnlyList<SystemBase> coreSystems,
        KernelCapabilityRegistry? kernelCapabilities = null,
        IReadOnlyList<LoadedSharedMod>? sharedMods = null,
        IReadOnlyList<LoadedMod>? activeMods = null,
        IReadOnlyList<LoadedSharedMod>? activeSharedMods = null)
    {
        if (mods is null) throw new ArgumentNullException(nameof(mods));
        if (coreSystems is null) throw new ArgumentNullException(nameof(coreSystems));

        var errors = new List<ValidationError>();
        var warnings = new List<ValidationWarning>();

        IReadOnlyList<LoadedMod> active = activeMods ?? Array.Empty<LoadedMod>();

        Dictionary<string, ModManifest> added = ManifestsById(mods, sharedMods ?? Array.Empty<LoadedSharedMod>());
        Dictionary<string, ModManifest> staying = ManifestsById(active, activeSharedMods ?? Array.Empty<LoadedSharedMod>());

        // An active shared mod that the batch names again is in both, and is judged with the batch.
        foreach (string modId in added.Keys)
            staying.Remove(modId);

        ManifestRules.CheckApiVersions(added, errors);
        ValidateWriteWriteConflicts(mods, active, coreSystems, errors);
        ValidateRegularModContractTypes(mods, errors);
        ManifestRules.CheckDependencyVersions(added, staying, errors);
        ValidateBridgeReplacements(mods, active, ContextsOf(mods, active, sharedMods, activeSharedMods), errors);

        if (kernelCapabilities is not null)
        {
            ValidateCapabilitySatisfiability(
                mods, active, kernelCapabilities, sharedMods, activeSharedMods, errors);
            ValidateModCapabilitiesAttributes(mods, errors);
        }

        if (sharedMods is not null)
        {
            ValidateSharedModCompliance(sharedMods, errors);
        }

        bool isValid = errors.Count == 0;
        return new ValidationReport(isValid, errors, warnings);
    }

    private readonly struct WriteEntry
    {
        public readonly string OwnerId;
        public readonly Type SystemType;
        public readonly HashSet<Type> Writes;
        public readonly bool InBatch;

        public WriteEntry(string ownerId, Type systemType, HashSet<Type> writes, bool inBatch)
        {
            OwnerId = ownerId;
            SystemType = systemType;
            Writes = writes;
            InBatch = inBatch;
        }

        public bool IsCore => OwnerId == CoreOwner;
    }

    /// <summary>
    /// Phase B: the graph refuses two writers of one component type, but its message cannot name
    /// the mods. This one does. A core system that a mod replaces is not in the graph, so it holds
    /// no write (MOD_OS_ARCHITECTURE section 6.1, explicit replaces).
    /// </summary>
    private static void ValidateWriteWriteConflicts(
        IReadOnlyList<LoadedMod> mods,
        IReadOnlyList<LoadedMod> activeMods,
        IReadOnlyList<SystemBase> coreSystems,
        List<ValidationError> errors)
    {
        var entries = new List<WriteEntry>();

        var replaced = new HashSet<string>(StringComparer.Ordinal);
        foreach (LoadedMod mod in activeMods)
            replaced.UnionWith(mod.Manifest.Replaces);
        foreach (LoadedMod mod in mods)
            replaced.UnionWith(mod.Manifest.Replaces);

        foreach (SystemBase core in coreSystems)
        {
            Type t = core.GetType();
            if (t.FullName is { } fqn && replaced.Contains(fqn))
                continue;
            HashSet<Type>? writes = ReadWrites(t);
            if (writes is not null && writes.Count > 0)
                entries.Add(new WriteEntry(CoreOwner, t, writes, inBatch: false));
        }

        AddWriteEntries(entries, activeMods, inBatch: false);
        AddWriteEntries(entries, mods, inBatch: true);

        for (int i = 0; i < entries.Count; i++)
        {
            WriteEntry a = entries[i];
            for (int j = i + 1; j < entries.Count; j++)
            {
                WriteEntry b = entries[j];
                if (!a.InBatch && !b.InBatch)
                    continue;
                // One system can be declared twice, and it does not conflict with itself.
                if (a.OwnerId == b.OwnerId && a.SystemType == b.SystemType)
                    continue;

                Type? shared = FindIntersection(a.Writes, b.Writes);
                if (shared is null)
                    continue;

                ReportConflict(errors, a, b, shared);
            }
        }
    }

    private static void AddWriteEntries(
        List<WriteEntry> entries, IReadOnlyList<LoadedMod> mods, bool inBatch)
    {
        foreach (LoadedMod mod in mods)
        {
            foreach (Type systemType in EnumerateDeclaredSystemTypes(mod))
            {
                HashSet<Type>? writes = ReadWrites(systemType);
                if (writes is not null && writes.Count > 0)
                    entries.Add(new WriteEntry(mod.ModId, systemType, writes, inBatch));
            }
        }
    }

    private static void ReportConflict(
        List<ValidationError> errors,
        WriteEntry a,
        WriteEntry b,
        Type component)
    {
        string aLabel = a.IsCore
            ? $"core system '{a.SystemType.FullName}'"
            : $"mod '{a.OwnerId}' system '{a.SystemType.FullName}'";
        string bLabel = b.IsCore
            ? $"core system '{b.SystemType.FullName}'"
            : $"mod '{b.OwnerId}' system '{b.SystemType.FullName}'";

        string message =
            $"Write-write conflict on '{component.FullName}': " +
            $"{aLabel} and {bLabel} both declare writes.";

        // One error for each mod of the batch, so that a UI can mark every card at fault. Core and
        // the active mods are only named: neither is at fault for what the batch adds.
        if (a.InBatch)
        {
            errors.Add(new ValidationError(
                a.OwnerId,
                ValidationErrorKind.WriteWriteConflict,
                message,
                ConflictingModId: b.IsCore ? null : b.OwnerId,
                ConflictingComponent: component));
        }
        if (b.InBatch && b.OwnerId != a.OwnerId)
        {
            errors.Add(new ValidationError(
                b.OwnerId,
                ValidationErrorKind.WriteWriteConflict,
                message,
                ConflictingModId: a.IsCore ? null : a.OwnerId,
                ConflictingComponent: component));
        }
    }

    private static HashSet<Type>? ReadWrites(Type systemType)
    {
        SystemAccessAttribute? access =
            systemType.GetCustomAttribute<SystemAccessAttribute>(inherit: false);
        if (access is null)
            return null;
        var set = new HashSet<Type>();
        foreach (Type t in access.Writes)
            set.Add(t);
        return set;
    }

    private static IEnumerable<Type> EnumerateDeclaredSystemTypes(LoadedMod mod)
    {
        foreach (Type t in mod.DeclaredSystemTypes)
        {
            if (ModLoader.IsSystemType(t))
                yield return t;
        }
    }

    private static Type? FindIntersection(HashSet<Type> a, HashSet<Type> b)
    {
        HashSet<Type> smaller = a.Count <= b.Count ? a : b;
        HashSet<Type> larger = ReferenceEquals(smaller, a) ? b : a;
        foreach (Type t in smaller)
        {
            if (larger.Contains(t))
                return t;
        }
        return null;
    }

    /// <summary>
    /// Phase E: a regular mod must not export a type that implements <see cref="IEvent"/> or
    /// <see cref="IModContract"/> (MOD_OS_ARCHITECTURE section 5.7, contract types live in shared
    /// mods). Its load context is private, so another mod would resolve a different
    /// <see cref="Type"/> and the two would never meet on the bus.
    /// </summary>
    private static void ValidateRegularModContractTypes(
        IReadOnlyList<LoadedMod> mods,
        List<ValidationError> errors)
    {
        foreach (LoadedMod mod in mods)
        {
            if (mod.Manifest.Kind != ModKind.Regular)
                continue;

            foreach (Assembly asm in mod.Context.Assemblies)
            {
                // A shared assembly this context delegated to belongs to the shared mod.
                if (AssemblyLoadContext.GetLoadContext(asm) != mod.Context)
                    continue;

                foreach (Type t in LoadableTypes.ExportedOf(asm))
                {
                    if (t == typeof(IEvent) || t == typeof(IModContract))
                        continue;

                    if (typeof(IEvent).IsAssignableFrom(t))
                        errors.Add(BuildContractTypeError(mod, asm, t, nameof(IEvent)));

                    if (typeof(IModContract).IsAssignableFrom(t))
                        errors.Add(BuildContractTypeError(mod, asm, t, nameof(IModContract)));
                }
            }
        }
    }

    private static ValidationError BuildContractTypeError(
        LoadedMod mod, Assembly asm, Type type, string interfaceName)
    {
        string asmName = asm.GetName().Name ?? asm.FullName ?? "<unknown>";
        return new ValidationError(
            mod.ModId,
            ValidationErrorKind.ContractTypeInRegularMod,
            $"Mod '{mod.ModId}' assembly '{asmName}' exports type " +
            $"'{type.FullName}' which implements '{interfaceName}'. Contract " +
            "and event types must live in shared mods so every regular mod " +
            "resolves to the same Type instance through the shared ALC — " +
            "move it to a separate mod with kind=\"shared\" " +
            "(MOD_OS_ARCHITECTURE section 5.7, contract types must live in shared mods).");
    }

    /// <summary>
    /// Phase C: something must provide every token in <c>capabilities.required</c>
    /// (MOD_OS_ARCHITECTURE section 3.5, static check at load time). The kernel does; or a listed
    /// regular dependency whose manifest declares the token as provided; or a listed dependency,
    /// regular or shared, that owns the type in the ledger. A mod that provides the token but is
    /// not listed as a dependency does not count.
    /// </summary>
    private static void ValidateCapabilitySatisfiability(
        IReadOnlyList<LoadedMod> mods,
        IReadOnlyList<LoadedMod> activeMods,
        KernelCapabilityRegistry kernelCapabilities,
        IReadOnlyList<LoadedSharedMod>? sharedMods,
        IReadOnlyList<LoadedSharedMod>? activeSharedMods,
        List<ValidationError> errors)
    {
        foreach (LoadedMod mod in mods)
        {
            foreach (string token in mod.Manifest.Capabilities.Required)
            {
                // Not Provides: that would accept a mod's token without a listed dependency.
                if (kernelCapabilities.ProvidesKernel(token))
                    continue;

                // The owner comes from the ledger and not from the token: a mod id may be the prefix
                // of another, so the text of a token does not say which mod it belongs to.
                int colon = token.IndexOf(':');
                string? tokenOwner = colon > 0
                    ? kernelCapabilities.OwnerOf(token.Substring(colon + 1))
                    : null;

                bool satisfied = false;
                foreach (ModDependency dep in mod.Manifest.Dependencies)
                {
                    LoadedMod? provider = FindMod(mods, dep.ModId) ?? FindMod(activeMods, dep.ModId);
                    if (provider is not null && provider.Manifest.Capabilities.ProvidesCapability(token))
                    {
                        satisfied = true;
                        break;
                    }

                    if (tokenOwner is not null
                        && string.Equals(tokenOwner, "mod." + dep.ModId, StringComparison.Ordinal)
                        && (provider is not null
                            || FindSharedMod(sharedMods, dep.ModId) is not null
                            || FindSharedMod(activeSharedMods, dep.ModId) is not null)
                        && kernelCapabilities.Provides(token))
                    {
                        satisfied = true;
                        break;
                    }
                }

                if (!satisfied)
                {
                    errors.Add(ManifestRules.MissingCapability(mod.ModId, token));
                }
            }
        }
    }

    /// <summary>
    /// Phase D: a token that a system declares in <see cref="ModCapabilitiesAttribute"/> must also
    /// be in <c>capabilities.required</c>, so that the manifest alone shows what a mod may reach
    /// (MOD_OS_ARCHITECTURE section 3.7, cross-checks).
    /// </summary>
    private static void ValidateModCapabilitiesAttributes(
        IReadOnlyList<LoadedMod> mods,
        List<ValidationError> errors)
    {
        foreach (LoadedMod mod in mods)
        {
            foreach (Type systemType in EnumerateDeclaredSystemTypes(mod))
            {
                ModCapabilitiesAttribute? attr =
                    systemType.GetCustomAttribute<ModCapabilitiesAttribute>(inherit: false);
                if (attr is null)
                    continue;

                foreach (string token in attr.Tokens)
                {
                    if (mod.Manifest.Capabilities.RequiresCapability(token))
                        continue;

                    errors.Add(new ValidationError(
                        mod.ModId,
                        ValidationErrorKind.MissingCapability,
                        $"System '{systemType.FullName}' in mod '{mod.ModId}' " +
                        $"declares [ModCapabilities(\"{token}\")] but the " +
                        $"manifest does not list '{token}' in capabilities.required."));
                }
            }
        }
    }

    private static LoadedSharedMod? FindSharedMod(IReadOnlyList<LoadedSharedMod>? sharedMods, string modId)
    {
        if (sharedMods is null)
            return null;

        foreach (LoadedSharedMod m in sharedMods)
        {
            if (m.ModId == modId)
                return m;
        }
        return null;
    }

    private static LoadedMod? FindMod(IReadOnlyList<LoadedMod> mods, string modId)
    {
        foreach (LoadedMod m in mods)
        {
            if (m.ModId == modId)
                return m;
        }
        return null;
    }

    private static Dictionary<string, ModManifest> ManifestsById(
        IReadOnlyList<LoadedMod> mods, IReadOnlyList<LoadedSharedMod> sharedMods)
    {
        var manifests = new Dictionary<string, ModManifest>(StringComparer.Ordinal);
        foreach (LoadedMod mod in mods)
            manifests[mod.ModId] = mod.Manifest;
        foreach (LoadedSharedMod mod in sharedMods)
            manifests[mod.ModId] = mod.Manifest;
        return manifests;
    }

    /// <summary>
    /// Phase H: a system named in <see cref="ModManifest.Replaces"/> must exist, must be marked
    /// <c>[BridgeImplementation(Replaceable = true)]</c>, and must have one replacer
    /// (MOD_OS_ARCHITECTURE section 6.2, conflict resolution and protection).
    /// </summary>
    private static void ValidateBridgeReplacements(
        IReadOnlyList<LoadedMod> mods,
        IReadOnlyList<LoadedMod> activeMods,
        IReadOnlyCollection<AssemblyLoadContext> contexts,
        List<ValidationError> errors)
    {
        HashSet<string> disputed = ManifestRules.CheckReplacements(
            ManifestsById(mods, Array.Empty<LoadedSharedMod>()),
            ManifestsById(activeMods, Array.Empty<LoadedSharedMod>()),
            errors);

        var fqnToMod = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (LoadedMod mod in mods)
        {
            foreach (string fqn in mod.Manifest.Replaces)
                fqnToMod[fqn] = mod.ModId;
        }

        foreach ((string fqn, string modId) in fqnToMod)
        {
            // Already reported.
            if (disputed.Contains(fqn))
                continue;

            Type? targetType = ResolveTypeIn(contexts, fqn);
            if (targetType is null)
            {
                errors.Add(new ValidationError(
                    modId,
                    ValidationErrorKind.UnknownSystemReplacement,
                    $"Mod '{modId}' replaces system '{fqn}' but no type with " +
                    "this fully-qualified name exists in any loaded assembly. " +
                    "Verify the FQN spelling and that the target assembly is " +
                    "loaded (MOD_OS_ARCHITECTURE section 6.2, conflict resolution " +
                    "and protection)."));
                continue;
            }

            BridgeImplementationAttribute? bridge =
                targetType.GetCustomAttribute<BridgeImplementationAttribute>(inherit: false);
            if (bridge is null || !bridge.Replaceable)
            {
                string reason = bridge is null
                    ? "is not marked as a bridge ([BridgeImplementation] attribute missing)"
                    : $"is marked [BridgeImplementation(Phase = {bridge.Phase})] but Replaceable=false";

                errors.Add(new ValidationError(
                    modId,
                    ValidationErrorKind.ProtectedSystemReplacement,
                    $"Mod '{modId}' replaces system '{fqn}' but the target " +
                    $"{reason}. Only systems with " +
                    "[BridgeImplementation(Replaceable = true)] may be " +
                    "superseded by mods (MOD_OS_ARCHITECTURE section 6.2, " +
                    "conflict resolution and protection). Contact the engine team if this " +
                    "system should become replaceable."));
            }
        }
    }

    /// <summary>
    /// The load contexts of the engine, of the active mods and of the batch, in this order. Not all of the process: one
    /// of a mod that has left can still be in memory, also from an earlier session, and what it holds is not there for
    /// this batch.
    /// </summary>
    private static List<AssemblyLoadContext> ContextsOf(
        IReadOnlyList<LoadedMod> mods,
        IReadOnlyList<LoadedMod> activeMods,
        IReadOnlyList<LoadedSharedMod>? sharedMods,
        IReadOnlyList<LoadedSharedMod>? activeSharedMods)
    {
        var contexts = new List<AssemblyLoadContext> { AssemblyLoadContext.Default };
        foreach (IReadOnlyList<LoadedSharedMod>? shared in new[] { activeSharedMods, sharedMods })
        {
            foreach (LoadedSharedMod mod in shared ?? Array.Empty<LoadedSharedMod>())
            {
                // All shared mods of a session are in one context.
                if (!contexts.Contains(mod.Context))
                    contexts.Add(mod.Context);
            }
        }
        foreach (LoadedMod mod in activeMods)
            contexts.Add(mod.Context);
        foreach (LoadedMod mod in mods)
            contexts.Add(mod.Context);
        return contexts;
    }

    /// <summary>
    /// Finds a type by its full name, because <see cref="ModManifest.Replaces"/> does not say which assembly holds it.
    /// </summary>
    private static Type? ResolveTypeIn(IReadOnlyCollection<AssemblyLoadContext> contexts, string fqn)
    {
        foreach (AssemblyLoadContext context in contexts)
        {
            foreach (Assembly asm in context.Assemblies)
            {
                Type? t = asm.GetType(fqn, throwOnError: false, ignoreCase: false);
                if (t is not null)
                    return t;
            }
        }
        return null;
    }

    /// <summary>
    /// Phase F: a shared mod vends types and has no code of its own to run
    /// (MOD_OS_ARCHITECTURE section 5.3, loader rules). Its manifest must leave
    /// <c>entryAssembly</c>, <c>entryType</c> and <c>replaces</c> empty, and its assembly must not
    /// implement <see cref="IMod"/>. A shared mod that exports no type is valid: it does nothing,
    /// and that harms nobody.
    /// </summary>
    private static void ValidateSharedModCompliance(
        IReadOnlyList<LoadedSharedMod> sharedMods,
        List<ValidationError> errors)
    {
        foreach (LoadedSharedMod mod in sharedMods)
        {
            ManifestRules.CheckSharedMod(mod.ModId, mod.Manifest, errors);

            foreach (Assembly asm in mod.Context.Assemblies)
            {
                // Every shared mod lives in the one shared context, so its assemblies include those
                // of the other shared mods. Each mod answers for its own.
                if (asm != mod.Assembly)
                    continue;

                // Not only the exported ones: the loader takes the entry point of a regular mod wherever
                // it finds one, so an internal IMod is the same mistake.
                foreach (Type t in LoadableTypes.Of(asm))
                {
                    if (t.IsAbstract || t.IsInterface) continue;
                    if (typeof(IMod).IsAssignableFrom(t))
                    {
                        string asmName = asm.GetName().Name ?? asm.FullName ?? "<unknown>";
                        errors.Add(new ValidationError(
                            mod.ModId,
                            ValidationErrorKind.SharedModWithEntryPoint,
                            $"Shared mod '{mod.ModId}' assembly '{asmName}' " +
                            $"contains type '{t.FullName}' implementing IMod. " +
                            "Shared mods are pure type vendors and cannot have " +
                            "entry points (MOD_OS_ARCHITECTURE section 5.3, loader " +
                            "rules). Move the IMod implementation to a separate regular " +
                            "mod, or change this manifest's kind to \"regular\"."));
                    }
                }
            }
        }
    }
}
