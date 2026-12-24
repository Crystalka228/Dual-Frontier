using System;

namespace DualFrontier.Application.Modding;

/// <summary>
/// Why a mod, or a whole batch of mods, was refused. The message of the error says the rest.
/// </summary>
public enum ValidationErrorKind
{
    /// <summary>
    /// The manifest asks for a version of the contracts that this engine does not satisfy.
    /// </summary>
    IncompatibleContractsVersion,

    /// <summary>
    /// A component type got no native type id: its layout differs from the one a live store of the same
    /// identity was made with, another mod registered the type first, or the world has no component
    /// registry.
    /// </summary>
    ComponentRegistrationFailed,

    /// <summary>
    /// Two systems declare that they write the same component type. A type has one writer in the whole
    /// graph.
    /// </summary>
    WriteWriteConflict,

    /// <summary>
    /// No order exists: the mods depend on each other in a cycle, or the graph of all systems could not
    /// be built, for a cycle or for a write conflict that only the whole graph shows.
    /// </summary>
    CyclicDependency,

    /// <summary>
    /// Something the load needs is not there or did not work: a mod that is neither in the batch nor
    /// loaded, the files or the free id of the mod, its <c>Initialize</c>, or a world seeder.
    /// </summary>
    MissingDependency,

    /// <summary>
    /// The manifest asks for a version of the mod API, or of another mod, that the one present does
    /// not satisfy.
    /// </summary>
    IncompatibleVersion,

    /// <summary>
    /// The manifest requires a capability that neither the engine nor a dependency of the mod
    /// provides.
    /// </summary>
    MissingCapability,

    /// <summary>
    /// A shared mod names an entry point or contains an <c>IMod</c>. A shared mod gives types to other
    /// mods and runs no code of its own.
    /// </summary>
    SharedModWithEntryPoint,

    /// <summary>
    /// A regular mod exports an <c>IModContract</c> or an <c>IEvent</c>. Other mods must be able to name
    /// such a type, so it lives in a shared mod.
    /// </summary>
    ContractTypeInRegularMod,

    /// <summary>
    /// Two mods, in the batch or active, replace the same engine system.
    /// </summary>
    BridgeReplacementConflict,

    /// <summary>
    /// The mod replaces a system that does not carry
    /// <c>[BridgeImplementation(Replaceable = true)]</c>.
    /// </summary>
    ProtectedSystemReplacement,

    /// <summary>
    /// The mod replaces a system type that no loaded assembly contains.
    /// </summary>
    UnknownSystemReplacement,

    /// <summary>
    /// A class component was registered without <c>[ManagedStorage]</c>.
    /// </summary>
    MissingManagedStorageAttribute,

    /// <summary>
    /// A subscriber of the fast tier takes longer than the tier allows (K-L15).
    /// </summary>
    FastTierContractViolation,

    /// <summary>
    /// The manifest declares a capability for one tier and the event type belongs to another.
    /// </summary>
    BusTierMismatch,

    /// <summary>
    /// An event type of the background tier declares no coalesce function, and the tier merges events
    /// by it.
    /// </summary>
    BackgroundCoalesceMissing,
}

/// <summary>
/// One reason for a refusal, attributed to a mod.
/// </summary>
/// <param name="ModId">Identifier of the mod the error belongs to.</param>
/// <param name="Kind">Category of the failure.</param>
/// <param name="Message">Human-readable diagnostic for the UI and the log.</param>
/// <param name="ConflictingModId">
/// The other mod, when applicable: the partner in a conflict, a dependency that is absent, or the other side of a
/// version that does not fit.
/// </param>
/// <param name="ConflictingComponent">Component type involved in a write-write conflict, when applicable.</param>
public sealed record ValidationError(
    string ModId,
    ValidationErrorKind Kind,
    string Message,
    string? ConflictingModId = null,
    Type? ConflictingComponent = null)
{
    /// <summary>
    /// True when a file causes the error: it is missing, unreadable, no assembly, or of a version that does
    /// not fit, or the mod it depends on is absent. Everything else is a defect of the mods or the engine,
    /// and so is whatever nobody has marked: an error in doubt must not pass for a folder that needs
    /// unpacking.
    /// </summary>
    public bool FileAtFault { get; init; }
}

/// <summary>What a <see cref="ValidationWarning"/> is about, for a reader in another language than its message.</summary>
public enum ValidationWarningKind
{
    /// <summary>Only the message says it.</summary>
    Other,

    /// <summary>An optional dependency is absent; <see cref="ValidationWarning.OtherModId"/> names it.</summary>
    OptionalDependencyAbsent,

    /// <summary>The mod runs without types of its own that do not load.</summary>
    TypesLeftOut,

    /// <summary>The mod was unloaded, and something it had registered may have stayed.</summary>
    UnloadIncomplete,

    /// <summary>The mod was unloaded, and its memory comes back only when the game is restarted.</summary>
    MemoryNotReleased,

    /// <summary>The mod was wanted and not loaded, because its id occurs more than once on the disk.</summary>
    RepeatedId,
}

/// <summary>
/// Something worth telling about a mod that did not stop the load or the unload.
/// </summary>
/// <param name="ModId">Identifier of the mod the warning belongs to.</param>
/// <param name="Message">Human-readable advisory text.</param>
public sealed record ValidationWarning(
    string ModId,
    string Message)
{
    /// <summary>What it is about.</summary>
    public ValidationWarningKind Kind { get; init; }

    /// <summary>The other mod it is about; null when there is none.</summary>
    public string? OtherModId { get; init; }
}
