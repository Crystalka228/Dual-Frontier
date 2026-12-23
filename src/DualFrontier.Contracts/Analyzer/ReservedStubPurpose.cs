namespace DualFrontier.Contracts.Analyzer;

/// <summary>
/// Why a surface marked with <see cref="ReservedStubAttribute"/> exists before its
/// implementation. There are two reasons and no others (CODING_STANDARDS section 5.1).
/// </summary>
public enum ReservedStubPurpose
{
    /// <summary>
    /// The surface has to exist for the code around it to compile or to satisfy an
    /// interface, for example a dispatch arm for a command nothing draws.
    /// </summary>
    BuildComposition,

    /// <summary>
    /// The surface fixes a designed shape before its first consumer, for example an
    /// interface a ratified document describes.
    /// </summary>
    ArchitecturalSketch,
}
