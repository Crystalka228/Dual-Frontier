namespace DualFrontier.Application.Modding;

/// <summary>A mod that the player has switched on and that a scene starts without.</summary>
/// <param name="ModId">The mod.</param>
/// <param name="Kind">
/// One of the constants. Only a mod that is <see cref="Refused"/> is itself the reason; the others come back by
/// themselves when the reason is gone.
/// </param>
/// <param name="Reason">What is said against it, in one sentence or more.</param>
/// <param name="Version">
/// The version that the reason speaks of; empty for a mod that is not on the disk.
/// </param>
internal sealed record ModLeftOut(string ModId, string Kind, string Reason, string Version)
{
    /// <summary>The disk holds no mod with the id, or more than one, so there is none to load.</summary>
    public const string NotOnDisk = "not-on-disk";

    /// <summary>It is off after an error, until the player switches it on again.</summary>
    public const string Off = "off";

    /// <summary>It was refused itself.</summary>
    public const string Refused = "refused";

    /// <summary>It needs another mod that does not start.</summary>
    public const string NeedsAnother = "needs-another";
}
