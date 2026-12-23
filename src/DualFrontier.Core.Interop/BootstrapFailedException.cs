using System;

namespace DualFrontier.Core.Interop;

/// <summary>
/// The native library is missing, belongs to another build or did not start. No native state is left to
/// clean up.
/// </summary>
public sealed class BootstrapFailedException : CannotStartException
{
    public BootstrapFailedException(
        string missing, string remedy, string? developerHint = null, Exception? inner = null)
        : base(missing, remedy, developerHint, inner) { }
}
