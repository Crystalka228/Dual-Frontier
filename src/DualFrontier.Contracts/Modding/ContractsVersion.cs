using System;
using System.Globalization;

namespace DualFrontier.Contracts.Modding;

/// <summary>
/// Immutable semantic version of the <c>DualFrontier.Contracts</c> assembly.
/// Mods declare the minimum version they require in
/// <see cref="ModManifest.RequiresContractsVersion"/>; the loader compares
/// against <see cref="Current"/> and rejects incompatible mods.
/// </summary>
public readonly struct ContractsVersion : IEquatable<ContractsVersion>
{
    /// <summary>
    /// Version of this build of the contracts assembly. It is raised by hand; which change raises which
    /// component is said in CONTRACTS section 4 (contract evolution).
    /// </summary>
    public static readonly ContractsVersion Current = new(2, 2, 1);

    /// <summary>
    /// Major component: bumped on breaking changes.
    /// </summary>
    public int Major { get; }

    /// <summary>
    /// Minor component: bumped on backward-compatible additions.
    /// </summary>
    public int Minor { get; }

    /// <summary>
    /// Patch component: bumped on bug fixes that do not touch API surface.
    /// </summary>
    public int Patch { get; }

    /// <summary>
    /// Creates a version with the given components. All components must be
    /// non-negative; otherwise <see cref="ArgumentOutOfRangeException"/>.
    /// </summary>
    public ContractsVersion(int major, int minor, int patch)
    {
        if (major < 0) throw new ArgumentOutOfRangeException(nameof(major));
        if (minor < 0) throw new ArgumentOutOfRangeException(nameof(minor));
        if (patch < 0) throw new ArgumentOutOfRangeException(nameof(patch));
        Major = major;
        Minor = minor;
        Patch = patch;
    }

    /// <summary>
    /// Parses <c>MAJOR.MINOR.PATCH</c>: three numbers without a sign, and nothing before, between or
    /// after them. Blanks around the whole text are ignored. This is the one grammar of a version;
    /// <see cref="VersionConstraint"/> adds the caret in front of it.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <exception cref="FormatException">The text has any other form.</exception>
    public static ContractsVersion Parse(string text)
    {
        if (text is null)
            throw new ArgumentNullException(nameof(text));

        return TryParseExact(text.Trim(), out ContractsVersion version)
            ? version
            : throw new FormatException(
                $"Invalid version '{text}'. Expected MAJOR.MINOR.PATCH, three numbers without a sign or a prefix.");
    }

    /// <summary><see cref="Parse"/> without the trimming and without the exception.</summary>
    internal static bool TryParseExact(string text, out ContractsVersion version)
    {
        version = default;
        string[] parts = text.Split('.');
        if (parts.Length != 3
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int major)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int minor)
            || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int patch))
        {
            return false;
        }

        version = new ContractsVersion(major, minor, patch);
        return true;
    }

    /// <summary>
    /// The caret rule (MOD_OS_ARCHITECTURE section 7, constraint syntax): the major versions are equal,
    /// and <paramref name="available"/> is not lower than <paramref name="required"/>.
    /// </summary>
    public static bool IsCompatible(ContractsVersion required, ContractsVersion available)
    {
        if (required.Major != available.Major)
            return false;
        if (required.Minor > available.Minor)
            return false;
        if (required.Minor == available.Minor && required.Patch > available.Patch)
            return false;
        return true;
    }

    /// <inheritdoc />
    public bool Equals(ContractsVersion other)
        => Major == other.Major && Minor == other.Minor && Patch == other.Patch;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ContractsVersion v && Equals(v);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Major, Minor, Patch);

    /// <inheritdoc />
    public override string ToString() => $"{Major}.{Minor}.{Patch}";

    /// <summary>Structural equality.</summary>
    public static bool operator ==(ContractsVersion left, ContractsVersion right) => left.Equals(right);

    /// <summary>Structural inequality.</summary>
    public static bool operator !=(ContractsVersion left, ContractsVersion right) => !left.Equals(right);
}
