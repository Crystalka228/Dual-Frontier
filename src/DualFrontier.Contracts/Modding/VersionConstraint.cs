using System;

namespace DualFrontier.Contracts.Modding;

/// <summary>Discriminates the constraint operator in a <see cref="VersionConstraint"/>.</summary>
public enum VersionConstraintKind
{
    /// <summary>Requires exactly the given version.</summary>
    Exact,

    /// <summary>Requires the same Major; Minor.Patch must be ≥ the constraint's floor.</summary>
    Caret,
}

/// <summary>
/// The version of the contracts or of another mod that a manifest asks for (MOD_OS_ARCHITECTURE
/// section 7, constraint syntax): a version, or a caret and a version.
/// </summary>
public readonly struct VersionConstraint : IEquatable<VersionConstraint>
{
    private const string CaretPrefix = "^";

    private readonly VersionConstraintKind _kind;
    private readonly ContractsVersion _floor;

    private VersionConstraint(VersionConstraintKind kind, ContractsVersion floor)
    {
        _kind = kind;
        _floor = floor;
    }

    /// <summary>The constraint operator: <see cref="VersionConstraintKind.Exact"/> or <see cref="VersionConstraintKind.Caret"/>.</summary>
    public VersionConstraintKind Kind => _kind;

    /// <summary>The minimum (floor) version encoded in the constraint string.</summary>
    public ContractsVersion Floor => _floor;

    /// <summary>The caret constraint with this floor.</summary>
    internal static VersionConstraint CaretFrom(ContractsVersion floor) => new(VersionConstraintKind.Caret, floor);

    /// <summary>
    /// Parses a constraint string of the form <c>[^]MAJOR.MINOR.PATCH</c>.
    /// Leading/trailing whitespace is stripped; whitespace after <c>^</c> is not permitted.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <c>null</c>.</exception>
    /// <exception cref="FormatException">
    /// What stands behind the optional <c>^</c> is not a version (<see cref="ContractsVersion.Parse"/>),
    /// a blank stands between the two, or the text begins with a tilde.
    /// </exception>
    public static VersionConstraint Parse(string text)
    {
        if (text is null)
            throw new ArgumentNullException(nameof(text));

        string trimmed = text.Trim();

        if (trimmed.StartsWith("~", StringComparison.Ordinal))
        {
            throw new FormatException(
                $"Tilde version constraints (e.g. '{text}') are not supported. " +
                "Use caret syntax instead: '^X.Y.Z' pins major and allows higher minor/patch.");
        }

        VersionConstraintKind kind;
        string versionText;

        if (trimmed.StartsWith(CaretPrefix, StringComparison.Ordinal))
        {
            kind = VersionConstraintKind.Caret;
            versionText = trimmed.Substring(CaretPrefix.Length);
        }
        else
        {
            kind = VersionConstraintKind.Exact;
            versionText = trimmed;
        }

        // Not Parse, which would ignore a blank behind the caret.
        if (!ContractsVersion.TryParseExact(versionText, out ContractsVersion floor))
            throw new FormatException(
                $"Invalid version constraint '{text}'. Expected [^]MAJOR.MINOR.PATCH, three numbers without a sign.");

        return new VersionConstraint(kind, floor);
    }

    /// <summary>
    /// Returns <c>true</c> when <paramref name="available"/> satisfies this constraint.
    /// <list type="bullet">
    ///   <item><see cref="VersionConstraintKind.Exact"/>: <paramref name="available"/> must equal <see cref="Floor"/>.</item>
    ///   <item><see cref="VersionConstraintKind.Caret"/>: same Major; Minor.Patch must be ≥ <see cref="Floor"/>.</item>
    /// </list>
    /// </summary>
    public bool IsSatisfiedBy(ContractsVersion available)
        => _kind == VersionConstraintKind.Exact
            ? available == _floor
            : ContractsVersion.IsCompatible(required: _floor, available);

    /// <inheritdoc/>
    public bool Equals(VersionConstraint other) => _kind == other._kind && _floor == other._floor;

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is VersionConstraint v && Equals(v);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(_kind, _floor);

    /// <summary>Returns the constraint in its canonical string form: <c>MAJOR.MINOR.PATCH</c> or <c>^MAJOR.MINOR.PATCH</c>.</summary>
    public override string ToString() =>
        _kind == VersionConstraintKind.Caret
            ? $"{CaretPrefix}{_floor}"
            : _floor.ToString();

    /// <summary>Structural equality.</summary>
    public static bool operator ==(VersionConstraint left, VersionConstraint right) => left.Equals(right);

    /// <summary>Structural inequality.</summary>
    public static bool operator !=(VersionConstraint left, VersionConstraint right) => !left.Equals(right);
}
