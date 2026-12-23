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
/// Checks a batch before any of its code is initialized, and reports each fault under the mod that
/// has it. The phases are named by letter in MOD_OS_ARCHITECTURE section 2.3 (parse time versus
/// batch time).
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

        ValidateContractsVersions(
            ManifestsById(mods, sharedMods ?? Array.Empty<LoadedSharedMod>()), errors);
        ValidateWriteWriteConflicts(mods, active, coreSystems, errors);
        ValidateRegularModContractTypes(mods, errors);
        ValidateInterModDependencyVersions(
            mods, active, sharedMods ?? Array.Empty<LoadedSharedMod>(),
            activeSharedMods ?? Array.Empty<LoadedSharedMod>(), errors);
        ValidateBridgeReplacements(mods, active, errors);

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

    /// <summary>
    /// Phase A: the kernel API version the mod asks for, against the version of this build
    /// (MOD_OS_ARCHITECTURE section 7, axis 1). The error kind tells the author which manifest
    /// field to change.
    /// </summary>
    private static void ValidateContractsVersions(
        Dictionary<string, ModManifest> manifests,
        List<ValidationError> errors)
    {
        ContractsVersion current = ContractsVersion.Current;

        foreach ((string modId, ModManifest manifest) in manifests)
        {
            bool byApiVersion = manifest.ApiVersion is not null;
            VersionConstraint constraint;
            try
            {
                constraint = manifest.EffectiveApiVersion;
            }
            catch (FormatException ex)
            {
                errors.Add(new ValidationError(
                    modId,
                    ValidationErrorKind.IncompatibleContractsVersion,
                    $"Mod '{modId}' has invalid requiresContracts: {ex.Message}"));
                continue;
            }

            if (constraint.IsSatisfiedBy(current))
                continue;

            errors.Add(byApiVersion
                ? new ValidationError(
                    modId,
                    ValidationErrorKind.IncompatibleVersion,
                    $"Mod '{modId}' requires DualFrontier.Contracts " +
                    $"{constraint} but the current build provides {current}. " +
                    "The kernel API constraint must be satisfied at load time " +
                    "(MOD_OS_ARCHITECTURE section 7, three SemVer axes: axis 1).") { FileAtFault = true }
                : new ValidationError(
                    modId,
                    ValidationErrorKind.IncompatibleContractsVersion,
                    $"Mod '{modId}' requires DualFrontier.Contracts {constraint.Floor} " +
                    $"but the current build provides {current}.") { FileAtFault = true });
        }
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
            if (t is null) continue;
            if (!typeof(SystemBase).IsAssignableFrom(t)
                && !typeof(DualFrontier.Contracts.Sdk.ISimulationSystem).IsAssignableFrom(t)) continue;
            if (t.IsAbstract) continue;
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

                Type[] exported;
                try
                {
                    exported = asm.GetExportedTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    exported = ex.Types as Type[] ?? Array.Empty<Type>();
                }

                foreach (Type t in exported)
                {
                    if (t is null) continue;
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
                    errors.Add(new ValidationError(
                        mod.ModId,
                        ValidationErrorKind.MissingCapability,
                        $"Mod '{mod.ModId}' requires capability '{token}' " +
                        "which is not provided by the kernel or any listed dependency."));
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

    /// <summary>
    /// Phase G: the version constraint of a dependency, against the version of the mod that provides
    /// it (MOD_OS_ARCHITECTURE section 7, three SemVer axes: axis 3). Either side may be a regular
    /// or a shared mod. A provider that is absent is the presence check of the pipeline, not a
    /// version fault. An active mod's constraint is checked against a provider that arrives with
    /// the batch.
    /// </summary>
    private static void ValidateInterModDependencyVersions(
        IReadOnlyList<LoadedMod> mods,
        IReadOnlyList<LoadedMod> activeMods,
        IReadOnlyList<LoadedSharedMod> sharedMods,
        IReadOnlyList<LoadedSharedMod> activeSharedMods,
        List<ValidationError> errors)
    {
        Dictionary<string, ModManifest> added = ManifestsById(mods, sharedMods);
        Dictionary<string, ModManifest> active = ManifestsById(activeMods, activeSharedMods);

        foreach (KeyValuePair<string, ModManifest> mod in added)
        {
            ValidateDependencyVersions(
                mod.Key, mod.Value,
                id => added.GetValueOrDefault(id) ?? active.GetValueOrDefault(id), errors);
        }
        foreach (KeyValuePair<string, ModManifest> mod in active)
        {
            // An active shared mod that the batch names again is in both, and was judged above.
            if (!added.ContainsKey(mod.Key))
                ValidateDependencyVersions(mod.Key, mod.Value, id => added.GetValueOrDefault(id), errors);
        }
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

    private static void ValidateDependencyVersions(
        string modId,
        ModManifest manifest,
        Func<string, ModManifest?> findProvider,
        List<ValidationError> errors)
    {
        foreach (ModDependency dep in manifest.Dependencies)
        {
            if (!dep.Version.HasValue)
                continue;

            ModManifest? provider = findProvider(dep.ModId);
            if (provider is null)
                continue;

            ContractsVersion providerVersion;
            try
            {
                providerVersion = ContractsVersion.Parse(provider.Version);
            }
            catch (FormatException ex)
            {
                errors.Add(new ValidationError(
                    dep.ModId,
                    ValidationErrorKind.IncompatibleVersion,
                    $"Mod '{dep.ModId}' has invalid version " +
                    $"'{provider.Version}': {ex.Message}. " +
                    "The version field must be a valid SemVer MAJOR.MINOR.PATCH " +
                    "(MOD_OS_ARCHITECTURE section 2.2, field reference)."));
                continue;
            }

            if (!dep.Version.Value.IsSatisfiedBy(providerVersion))
            {
                errors.Add(new ValidationError(
                    modId,
                    ValidationErrorKind.IncompatibleVersion,
                    $"Mod '{modId}' requires '{dep.ModId}' version " +
                    $"{dep.Version.Value} but the loaded version is " +
                    $"{providerVersion}. Inter-mod dependency version " +
                    "constraints must be satisfied (MOD_OS_ARCHITECTURE " +
                    "section 7, three SemVer axes: axis 3). Update one or both mods, or remove the " +
                    "dependency.") { FileAtFault = true });
            }
        }
    }

    /// <summary>
    /// Phase H: a system named in <see cref="ModManifest.Replaces"/> must exist, must be marked
    /// <c>[BridgeImplementation(Replaceable = true)]</c>, and must have one replacer
    /// (MOD_OS_ARCHITECTURE section 6.2, conflict resolution and protection). Two replacers are an
    /// error and not a question of priority: the player decides which mod to disable.
    /// </summary>
    private static void ValidateBridgeReplacements(
        IReadOnlyList<LoadedMod> mods,
        IReadOnlyList<LoadedMod> activeMods,
        List<ValidationError> errors)
    {
        var activeReplacers = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (LoadedMod mod in activeMods)
        {
            foreach (string fqn in mod.Manifest.Replaces)
                activeReplacers[fqn] = mod.ModId;
        }

        var fqnToMod = new Dictionary<string, string>(StringComparer.Ordinal);
        var conflictedFqns = new HashSet<string>(StringComparer.Ordinal);

        foreach (LoadedMod mod in mods)
        {
            foreach (string fqn in mod.Manifest.Replaces)
            {
                if (activeReplacers.TryGetValue(fqn, out string? activeModId))
                {
                    conflictedFqns.Add(fqn);
                    errors.Add(BuildReplacementConflict(mod.ModId, activeModId, fqn));
                }

                if (fqnToMod.TryGetValue(fqn, out string? existingModId))
                {
                    conflictedFqns.Add(fqn);
                    errors.Add(BuildReplacementConflict(mod.ModId, existingModId, fqn));
                    errors.Add(BuildReplacementConflict(existingModId, mod.ModId, fqn));
                }
                else
                {
                    fqnToMod[fqn] = mod.ModId;
                }
            }
        }

        foreach (KeyValuePair<string, string> kv in fqnToMod)
        {
            string fqn = kv.Key;
            string modId = kv.Value;

            // Already reported.
            if (conflictedFqns.Contains(fqn))
                continue;

            Type? targetType = ResolveTypeAcrossAssemblies(fqn);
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

    private static ValidationError BuildReplacementConflict(string modId, string otherModId, string fqn)
        => new(
            modId,
            ValidationErrorKind.BridgeReplacementConflict,
            $"Mod '{modId}' replaces system '{fqn}' which is " +
            $"also replaced by mod '{otherModId}'. Two mods may not replace " +
            "the same system (MOD_OS_ARCHITECTURE section 6.2, conflict " +
            "resolution and protection) — disable one of the conflicting mods.",
            ConflictingModId: otherModId);

    /// <summary>
    /// Finds a type by full name in every loaded assembly, because
    /// <see cref="ModManifest.Replaces"/> does not say which assembly holds it.
    /// </summary>
    private static Type? ResolveTypeAcrossAssemblies(string fqn)
    {
        foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type? t = asm.GetType(fqn, throwOnError: false, ignoreCase: false);
            if (t is not null)
                return t;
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
            if (!string.IsNullOrEmpty(mod.Manifest.EntryAssembly))
            {
                errors.Add(new ValidationError(
                    mod.ModId,
                    ValidationErrorKind.SharedModWithEntryPoint,
                    $"Shared mod '{mod.ModId}' has non-empty entryAssembly " +
                    $"('{mod.Manifest.EntryAssembly}'). Shared mods are pure " +
                    "type vendors (MOD_OS_ARCHITECTURE section 5.3, loader " +
                    "rules) — remove the entryAssembly field from the manifest."));
            }

            if (!string.IsNullOrEmpty(mod.Manifest.EntryType))
            {
                errors.Add(new ValidationError(
                    mod.ModId,
                    ValidationErrorKind.SharedModWithEntryPoint,
                    $"Shared mod '{mod.ModId}' has non-empty entryType " +
                    $"('{mod.Manifest.EntryType}'). Shared mods are pure type " +
                    "vendors (MOD_OS_ARCHITECTURE section 5.3, loader rules) " +
                    "— remove the entryType field from the manifest."));
            }

            if (mod.Manifest.Replaces.Count > 0)
            {
                errors.Add(new ValidationError(
                    mod.ModId,
                    ValidationErrorKind.SharedModWithEntryPoint,
                    $"Shared mod '{mod.ModId}' has non-empty replaces. Shared " +
                    "mods cannot replace systems — they have no executable " +
                    "code (MOD_OS_ARCHITECTURE section 5.3, loader rules). Remove " +
                    "the replaces field from the manifest."));
            }

            foreach (Assembly asm in mod.Context.Assemblies)
            {
                // Every shared mod lives in the one shared context, so its assemblies include those
                // of the other shared mods. Each mod answers for its own.
                if (asm != mod.Assembly)
                    continue;

                Type[] exported;
                try
                {
                    exported = asm.GetExportedTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    exported = ex.Types as Type[] ?? Array.Empty<Type>();
                }

                foreach (Type t in exported)
                {
                    if (t is null) continue;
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
