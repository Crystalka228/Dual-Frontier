using System;
using System.Collections.Generic;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Modding;

namespace DualFrontier.Application.Modding;

/// <summary>
/// Everything that manifests alone show against a batch of mods. The pipeline asks before it unloads or loads
/// anything, and the mod menu before it offers a change, so that a refusal which can be known comes while nothing
/// has happened. What only the assemblies show is left to <see cref="ContractValidator"/>.
///
/// <para>
/// <c>arriving</c> are the mods that come in and <c>staying</c> the active ones beside them, both regular and
/// shared; no id is in both. Nothing is reported that does not involve the batch.
/// </para>
/// </summary>
internal static class ManifestRules
{
    /// <summary>Runs all rules. An empty list means that the manifests are no reason for a refusal.</summary>
    /// <param name="arriving">The mods that come in, by id.</param>
    /// <param name="staying">The active mods that stay, by id.</param>
    /// <param name="ledger">Says what the kernel provides.</param>
    public static List<ValidationError> Judge(
        IReadOnlyDictionary<string, ModManifest> arriving,
        IReadOnlyDictionary<string, ModManifest> staying,
        KernelCapabilityRegistry ledger)
    {
        var errors = new List<ValidationError>();
        CheckCycles(arriving, staying, errors);
        foreach (ModManifest manifest in arriving.Values)
        {
            foreach (ModDependency dep in manifest.Dependencies)
            {
                if (!dep.IsOptional && !arriving.ContainsKey(dep.ModId) && !staying.ContainsKey(dep.ModId))
                    errors.Add(ModIntegrationPipeline.MissingDependency(manifest.Id, dep.ModId));
            }
        }
        CheckApiVersions(arriving, errors);
        CheckDependencyVersions(arriving, staying, errors);
        CheckReplacements(arriving, staying, errors);
        foreach ((string modId, ModManifest manifest) in arriving)
        {
            if (HasToBeGivenItsCapabilities(manifest))
                CheckCapabilities(modId, manifest, id => arriving.GetValueOrDefault(id) ?? staying.GetValueOrDefault(id), ledger, errors);
            if (manifest.Kind == ModKind.Shared)
                CheckSharedMod(modId, manifest, errors);
        }
        return errors;
    }

    /// <summary>The manifests of both, the arriving ones first.</summary>
    public static Dictionary<string, ModManifest> Together(
        IReadOnlyDictionary<string, ModManifest> arriving, IReadOnlyDictionary<string, ModManifest> staying)
    {
        var known = new Dictionary<string, ModManifest>(arriving, StringComparer.Ordinal);
        foreach ((string modId, ModManifest manifest) in staying)
            known.TryAdd(modId, manifest);
        return known;
    }

    /// <summary>The manifests of one kind.</summary>
    public static List<ModManifest> OfKind(IReadOnlyDictionary<string, ModManifest> manifests, ModKind kind)
    {
        var result = new List<ModManifest>(manifests.Count);
        foreach (ModManifest manifest in manifests.Values)
        {
            if (manifest.Kind == kind)
                result.Add(manifest);
        }
        return result;
    }

    /// <summary>
    /// Phase A: the kernel API version a mod asks for, against the version of this build
    /// (MOD_OS_ARCHITECTURE section 7, axis 1). The error kind tells the author which manifest
    /// field to change.
    /// </summary>
    public static void CheckApiVersions(IReadOnlyDictionary<string, ModManifest> manifests, List<ValidationError> errors)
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

    /// <summary>
    /// Phase G: the version constraint of a dependency, against the version of the mod that provides
    /// it (MOD_OS_ARCHITECTURE section 7, three SemVer axes: axis 3). Either side may be a regular
    /// or a shared mod. A provider that is absent is the presence check of the pipeline, not a
    /// version fault. The constraint of a mod that stays is checked against a provider that arrives.
    /// </summary>
    public static void CheckDependencyVersions(
        IReadOnlyDictionary<string, ModManifest> arriving,
        IReadOnlyDictionary<string, ModManifest> staying,
        List<ValidationError> errors)
    {
        foreach ((string modId, ModManifest manifest) in arriving)
        {
            CheckDependencyVersions(
                modId, manifest, id => arriving.GetValueOrDefault(id) ?? staying.GetValueOrDefault(id), errors);
        }
        foreach ((string modId, ModManifest manifest) in staying)
            CheckDependencyVersions(modId, manifest, id => arriving.GetValueOrDefault(id), errors);
    }

    /// <summary>
    /// Phase H, the part between mods: two of them must not replace one system (MOD_OS_ARCHITECTURE section 6.2,
    /// conflict resolution and protection). Two replacers are an error and not a question of priority: the player
    /// decides which mod to disable. Returns the names of the systems in dispute.
    /// </summary>
    public static HashSet<string> CheckReplacements(
        IReadOnlyDictionary<string, ModManifest> arriving,
        IReadOnlyDictionary<string, ModManifest> staying,
        List<ValidationError> errors)
    {
        var stayingReplacers = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach ((string modId, ModManifest manifest) in staying)
        {
            foreach (string fqn in manifest.Replaces)
                stayingReplacers[fqn] = modId;
        }

        var arrivingReplacers = new Dictionary<string, string>(StringComparer.Ordinal);
        var disputed = new HashSet<string>(StringComparer.Ordinal);
        foreach ((string modId, ModManifest manifest) in arriving)
        {
            foreach (string fqn in manifest.Replaces)
            {
                if (stayingReplacers.TryGetValue(fqn, out string? activeModId))
                {
                    disputed.Add(fqn);
                    errors.Add(ReplacementConflict(modId, activeModId, fqn));
                }

                if (arrivingReplacers.TryGetValue(fqn, out string? otherModId))
                {
                    disputed.Add(fqn);
                    errors.Add(ReplacementConflict(modId, otherModId, fqn));
                    errors.Add(ReplacementConflict(otherModId, modId, fqn));
                }
                else
                {
                    arrivingReplacers[fqn] = modId;
                }
            }
        }
        return disputed;
    }

    /// <summary>
    /// The part of phase F that the manifest shows: a shared mod vends types and has no code of its own to run
    /// (MOD_OS_ARCHITECTURE section 5.3, loader rules), so <c>entryAssembly</c>, <c>entryType</c> and
    /// <c>replaces</c> must be empty.
    /// </summary>
    public static void CheckSharedMod(string modId, ModManifest manifest, List<ValidationError> errors)
    {
        if (!string.IsNullOrEmpty(manifest.EntryAssembly))
        {
            errors.Add(new ValidationError(
                modId,
                ValidationErrorKind.SharedModWithEntryPoint,
                $"Shared mod '{modId}' has non-empty entryAssembly " +
                $"('{manifest.EntryAssembly}'). Shared mods are pure " +
                "type vendors (MOD_OS_ARCHITECTURE section 5.3, loader " +
                "rules) — remove the entryAssembly field from the manifest."));
        }

        if (!string.IsNullOrEmpty(manifest.EntryType))
        {
            errors.Add(new ValidationError(
                modId,
                ValidationErrorKind.SharedModWithEntryPoint,
                $"Shared mod '{modId}' has non-empty entryType " +
                $"('{manifest.EntryType}'). Shared mods are pure type " +
                "vendors (MOD_OS_ARCHITECTURE section 5.3, loader rules) " +
                "— remove the entryType field from the manifest."));
        }

        if (manifest.Replaces.Count > 0)
        {
            errors.Add(new ValidationError(
                modId,
                ValidationErrorKind.SharedModWithEntryPoint,
                $"Shared mod '{modId}' has non-empty replaces. Shared " +
                "mods cannot replace systems — they have no executable " +
                "code (MOD_OS_ARCHITECTURE section 5.3, loader rules). Remove " +
                "the replaces field from the manifest."));
        }
    }

    /// <summary>A shared mod runs no code that could use a capability, so nobody asks what it requires.</summary>
    public static bool HasToBeGivenItsCapabilities(ModManifest manifest) => manifest.Kind == ModKind.Regular;

    /// <summary>
    /// Whether a mod can be the one that gives a capability, as far as its manifest shows: it declares it, or the
    /// token is named after it. Without a manifest only the name counts.
    /// </summary>
    public static bool CanGive(string modId, ModManifest? provider, string token)
        => IsNamedAfter(token, modId) || provider?.Capabilities.ProvidesCapability(token) == true;

    /// <summary>Whether a token begins with the id of the mod.</summary>
    public static bool IsNamedAfter(string token, string modId)
        => token.StartsWith($"mod.{modId}.", StringComparison.Ordinal);

    /// <summary>The error of a capability that nobody provides, whoever finds it.</summary>
    public static ValidationError MissingCapability(string modId, string token) => new(
        modId,
        ValidationErrorKind.MissingCapability,
        $"Mod '{modId}' requires capability '{token}' " +
        "which is not provided by the kernel or any listed dependency.");

    /// <summary>An active mod in a cycle is not refused: it is named in the errors of the others.</summary>
    private static void CheckCycles(
        IReadOnlyDictionary<string, ModManifest> arriving,
        IReadOnlyDictionary<string, ModManifest> staying,
        List<ValidationError> errors)
    {
        // The active mods are ordered too: a dependency that arrives after its dependent can close a
        // cycle that neither batch shows alone.
        Dictionary<string, ModManifest> known = Together(arriving, staying);
        AddThoseOfTheBatch(ModIntegrationPipeline.TopoSortSharedMods(OfKind(known, ModKind.Shared), known).CycleErrors);
        AddThoseOfTheBatch(ModIntegrationPipeline.TopoSortRegularMods(OfKind(known, ModKind.Regular), known).CycleErrors);

        void AddThoseOfTheBatch(IReadOnlyList<ValidationError> cycleErrors)
        {
            foreach (ValidationError error in cycleErrors)
            {
                if (arriving.ContainsKey(error.ModId))
                    errors.Add(error);
            }
        }
    }

    private static void CheckDependencyVersions(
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
                    "(MOD_OS_ARCHITECTURE section 2.2, field reference).",
                    ConflictingModId: modId));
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
                    "dependency.",
                    ConflictingModId: dep.ModId) { FileAtFault = true });
            }
        }
    }

    /// <summary>
    /// The part of phase C that is certain before a load (MOD_OS_ARCHITECTURE section 3.5, static check at load
    /// time). A token names its owner, so one that neither the kernel, nor the manifest of a listed dependency,
    /// nor the name of one stands behind will not be provided by any assembly. Whether a dependency that is named
    /// really has the type only its load shows.
    /// </summary>
    private static void CheckCapabilities(
        string modId,
        ModManifest manifest,
        Func<string, ModManifest?> findProvider,
        KernelCapabilityRegistry ledger,
        List<ValidationError> errors)
    {
        foreach (string token in manifest.Capabilities.Required)
        {
            if (!ledger.ProvidesKernel(token) && !CanComeFromADependency(token))
                errors.Add(MissingCapability(modId, token));
        }

        bool CanComeFromADependency(string token)
        {
            foreach (ModDependency dep in manifest.Dependencies)
            {
                if (findProvider(dep.ModId) is { } provider && CanGive(dep.ModId, provider, token))
                    return true;
            }
            return false;
        }
    }

    private static ValidationError ReplacementConflict(string modId, string otherModId, string fqn)
        => new(
            modId,
            ValidationErrorKind.BridgeReplacementConflict,
            $"Mod '{modId}' replaces system '{fqn}' which is " +
            $"also replaced by mod '{otherModId}'. Two mods may not replace " +
            "the same system (MOD_OS_ARCHITECTURE section 6.2, conflict " +
            "resolution and protection) — disable one of the conflicting mods.",
            ConflictingModId: otherModId);
}
