using System.Globalization;

namespace DualFrontier.DevBridge.Client;

/// <summary>The whole numbers an argument may be, and the sentence for one it may not.</summary>
public sealed record WholeNumber(int Minimum, int Maximum = int.MaxValue)
{
    /// <summary>
    /// <paramref name="number"/> when it is in the range. <paramref name="written"/> is what the caller wrote,
    /// and <paramref name="name"/> what that stands for in the caller's own form.
    /// </summary>
    /// <exception cref="UsageException">It is outside, or null because it was no whole number.</exception>
    public int Require(string name, int? number, string written)
        => number is int given && given >= Minimum && given <= Maximum
            ? given
            : throw new UsageException(string.Create(
                CultureInfo.InvariantCulture,
                $"{name} is a whole number {(Maximum == int.MaxValue ? $"of {Minimum} or more" : $"from {Minimum} to {Maximum}")}, not {written}"));
}
