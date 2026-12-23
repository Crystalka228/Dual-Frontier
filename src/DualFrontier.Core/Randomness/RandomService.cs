using System;
using DualFrontier.Contracts.Core;

namespace DualFrontier.Core.Randomness;

/// <summary>
/// The seeded randomness of a session (TIME_AND_CONSISTENCY_MODEL section 6). A
/// draw depends on the world seed, the system, the current tick, the entity and
/// the number of the draw in its stream, and on nothing else: not on which
/// entities or systems drew before, nor on the thread.
/// </summary>
internal sealed class RandomService
{
    private readonly ulong _worldState;
    private readonly Func<long> _simTick;

    /// <param name="worldSeed">The seed of the world.</param>
    /// <param name="simTick">
    /// Reads the current simulation tick. It is called from the threads that run
    /// systems, so it must return the same value for the whole of a phase.
    /// </param>
    public RandomService(int worldSeed, Func<long> simTick)
    {
        _simTick = simTick ?? throw new ArgumentNullException(nameof(simTick));
        _worldState = RandomStream.Combine(0, unchecked((ulong)worldSeed));
    }

    /// <summary>
    /// The stream of <paramref name="system"/> for <paramref name="entity"/> on
    /// the current tick. Asking twice on one tick gives the same draws, so a
    /// system takes all the draws it needs for an entity from one stream.
    /// </summary>
    /// <param name="system">
    /// The system's own type. Its full name is the key, which does not move with
    /// the order in which systems are registered.
    /// </param>
    /// <param name="entity">
    /// What is being drawn for; <see cref="EntityId.Invalid"/> for a draw that
    /// belongs to no entity.
    /// </param>
    /// <exception cref="ArgumentException">
    /// The type is generic. Its full name carries assembly versions, and an
    /// adapter over several systems would give them one key.
    /// </exception>
    public RandomStream Stream(Type system, EntityId entity)
    {
        if (system is null) throw new ArgumentNullException(nameof(system));
        if (system.IsGenericType || system.FullName is not { } key)
            throw new ArgumentException("A random stream is keyed by a non-generic system type.", nameof(system));

        ulong state = RandomStream.Combine(_worldState, HashKey(key));
        state = RandomStream.Combine(state, unchecked((ulong)_simTick()));
        state = RandomStream.Combine(state, ((ulong)(uint)entity.Index << 32) | (uint)entity.Version);
        return new RandomStream(state);
    }

    // FNV-1a over the UTF-16 code units, low byte first. string.GetHashCode
    // differs from one process to the next.
    private static ulong HashKey(string key)
    {
        ulong hash = 0xCBF29CE484222325UL;
        foreach (char c in key)
        {
            unchecked
            {
                hash = (hash ^ (byte)c) * 0x100000001B3UL;
                hash = (hash ^ (byte)(c >> 8)) * 0x100000001B3UL;
            }
        }
        return hash;
    }
}
