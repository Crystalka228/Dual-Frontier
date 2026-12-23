using System;
using System.Collections.Generic;

namespace DualFrontier.Contracts.Modding;

/// <summary>Identifies the structural role of a mod in the load graph.</summary>
public enum ModKind
{
    /// <summary>Default. Has an IMod entry point, registers systems and components.</summary>
    Regular,

    /// <summary>
    /// Pure type vendor. No IMod entry point. Assembly is loaded into the
    /// shared AssemblyLoadContext so all regular mods see identical Type instances.
    /// </summary>
    Shared,
}

/// <summary>
/// Metadata of a mod. Populated from <c>mod.manifest.json</c> at load time.
/// Used by <c>ModLoader</c> to resolve dependencies and by the UI to present
/// the mod to the user.
/// </summary>
public sealed class ModManifest
{
    /// <summary>
    /// Manifest schema version. <c>ManifestParser</c> accepts <c>"3"</c> and nothing else, and a
    /// manifest on disk must state it (MOD_OS_ARCHITECTURE section 2, Manifest v3). The default
    /// serves code that builds a manifest object itself.
    /// </summary>
    public string ManifestVersion { get; init; } = "3";

    /// <summary>
    /// Unique mod identifier in reverse-domain style (e.g.
    /// <c>com.example.voidmagic</c>). Used as the key in all registries.
    /// </summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>
    /// Human-readable name of the mod, shown in the mod menu.
    /// </summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// SemVer version of the mod itself (e.g. <c>1.2.0</c>).
    /// Independent from the contracts version.
    /// </summary>
    public string Version { get; init; } = "0.0.0";

    /// <summary>
    /// Author displayed in the mod menu; free-form string.
    /// </summary>
    public string Author { get; init; } = string.Empty;

    /// <summary>
    /// Lowest <c>DualFrontier.Contracts</c> version the mod accepts, as <c>MAJOR.MINOR.PATCH</c>.
    /// Read through <see cref="EffectiveApiVersion"/> when <see cref="ApiVersion"/> is absent; a
    /// new manifest declares <see cref="ApiVersion"/>. The default is the lowest version of the
    /// current contract major, so a manifest that names no version targets the shipped contract.
    /// </summary>
    public string RequiresContractsVersion { get; init; } = "2.0.0";

    /// <summary>
    /// File name of the entry assembly inside the mod package (e.g.
    /// <c>VoidMagic.dll</c>). Empty string means the loader uses
    /// <c>{Id}.dll</c> by convention.
    /// </summary>
    public string EntryAssembly { get; init; } = string.Empty;

    /// <summary>
    /// Fully-qualified type name implementing <c>IMod</c> inside
    /// <see cref="EntryAssembly"/>. Empty string lets the loader locate the
    /// implementation by scanning the assembly for a single <c>IMod</c>.
    /// </summary>
    public string EntryType { get; init; } = string.Empty;

    /// <summary>
    /// Mod dependencies with optional version constraints and an optional
    /// flag. Absence of any required dependency blocks loading of the mod.
    /// </summary>
    public IReadOnlyList<ModDependency> Dependencies { get; init; } = Array.Empty<ModDependency>();

    /// <summary>
    /// Structural role of the mod. <see cref="ModKind.Regular"/> mods have an
    /// <c>IMod</c> entry point; <see cref="ModKind.Shared"/> assemblies act as
    /// pure type vendors loaded into the shared assembly load context.
    /// </summary>
    public ModKind Kind { get; init; } = ModKind.Regular;

    /// <summary>
    /// Version constraint against <c>DualFrontier.Contracts</c>. When it is
    /// <see langword="null"/>, <see cref="RequiresContractsVersion"/> applies.
    /// </summary>
    public VersionConstraint? ApiVersion { get; init; }

    /// <summary>
    /// When <see langword="true"/>, the mod opts in to mid-session reload.
    /// When <see langword="false"/> (default), the mod cannot be reloaded
    /// without a full session restart.
    /// </summary>
    public bool HotReload { get; init; }

    /// <summary>
    /// Fully-qualified type names of kernel bridge systems that this mod
    /// supersedes. Each target system must be marked
    /// <c>[BridgeImplementation(Replaceable = true)]</c>; otherwise the
    /// loader rejects the manifest with
    /// <c>ValidationErrorKind.ProtectedSystemReplacement</c>.
    /// </summary>
    public IReadOnlyList<string> Replaces { get; init; } = Array.Empty<string>();

    /// <summary>
    /// Required and provided capabilities declared by the manifest;
    /// <see cref="ManifestCapabilities.Empty"/> when it declares none.
    /// </summary>
    public ManifestCapabilities Capabilities { get; init; } = ManifestCapabilities.Empty;

    /// <summary>
    /// The constraint the loader applies: <see cref="ApiVersion"/>, or else
    /// <see cref="RequiresContractsVersion"/> read as a caret constraint, because that field names
    /// a lowest version within a major and not one exact version (MOD_OS_ARCHITECTURE section 7,
    /// axis 1).
    /// </summary>
    /// <exception cref="FormatException">
    /// <see cref="RequiresContractsVersion"/> applies and is not a version.
    /// </exception>
    public VersionConstraint EffectiveApiVersion =>
        ApiVersion ?? VersionConstraint.Parse($"^{ContractsVersion.Parse(RequiresContractsVersion)}");
}
