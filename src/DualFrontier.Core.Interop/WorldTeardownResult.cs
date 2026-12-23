namespace DualFrontier.Core.Interop;

/// <summary>
/// Outcome of <see cref="NativeWorld.DisposeChecked"/>. A world with outstanding
/// borrows refuses at once: <see cref="Destroyed"/> is <see langword="false"/> and
/// <see cref="ActiveSpans"/> and <see cref="ActiveBatches"/> report them. The
/// session shutdown then fails fast (К-L20; RESOURCE_OWNERSHIP_AND_LIFETIME
/// section 6.2).
/// </summary>
public readonly record struct WorldTeardownResult(bool Destroyed, int ActiveSpans, int ActiveBatches);
