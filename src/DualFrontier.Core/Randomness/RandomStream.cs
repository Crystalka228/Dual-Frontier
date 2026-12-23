using System;

namespace DualFrontier.Core.Randomness;

/// <summary>
/// A sequence of SplitMix64 draws. The generator is written out here because the
/// draws are part of what a world seed reproduces: they must not change with the
/// runtime, and <see cref="Random"/> gives no such promise
/// (TIME_AND_CONSISTENCY_MODEL section 6).
///
/// <para>
/// The stream is a value: its position lives in the variable that holds it and
/// nowhere else, so nothing has to be saved. A copy repeats the draws of the
/// original, so hold it in one local and do not pass it by value.
/// </para>
/// </summary>
internal struct RandomStream
{
    private const ulong Increment = 0x9E3779B97F4A7C15UL;

    private ulong _state;

    public RandomStream(ulong seed) => _state = seed;

    /// <summary>The next draw, uniform over all 64-bit values.</summary>
    public ulong NextUInt64()
    {
        _state = unchecked(_state + Increment);
        return Finalize(_state);
    }

    /// <summary>
    /// The next draw, from <paramref name="minInclusive"/> up to but not including
    /// <paramref name="maxExclusive"/>. It takes exactly one 64-bit draw, so the
    /// bias stays below one part in four billion for any range.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The range is empty.</exception>
    public int NextInt(int minInclusive, int maxExclusive)
    {
        if (maxExclusive <= minInclusive)
            throw new ArgumentOutOfRangeException(nameof(maxExclusive), maxExclusive, "The range is empty.");
        ulong range = (ulong)((long)maxExclusive - minInclusive);
        ulong offset = System.Math.BigMul(NextUInt64(), range, out _);
        return (int)(minInclusive + (long)offset);
    }

    /// <summary>
    /// Folds one more coordinate into a seed. For a fixed seed, different values
    /// give different results.
    /// </summary>
    internal static ulong Combine(ulong seed, ulong value) => Finalize(unchecked((seed ^ value) + Increment));

    private static ulong Finalize(ulong z)
    {
        unchecked
        {
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }
}
