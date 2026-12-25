using System;
using DualFrontier.Contracts.Modding;

namespace DualFrontier.Application.Modding;

/// <summary>
/// Holds the contracts that mods give each other. One mod owns a contract type, so that a consumer knows whose
/// object it gets; any number of mods read it.
///
/// <para>
/// An entry belongs to one load of its mod. A load that is about to leave is hidden (<see cref="Hide"/>): its
/// entries are kept, and neither answer nor stand in the way of what comes. So several entries can be there for
/// one contract type, and at most one of them answers.
/// </para>
/// </summary>
internal interface IModContractStore
{
    /// <summary><see cref="Publish{T}(string, int, T)"/> for a mod whose loads nobody counts; it is load 0.</summary>
    void Publish<T>(string modId, T contract) where T : IModContract;

    /// <summary>
    /// Publishes a contract for one load of a mod. What the same load has published under the type is replaced,
    /// and whoever would get the old one gets the new one.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Another mod, or another load of the mod, that is not hidden has an entry of the type.
    /// </exception>
    void Publish<T>(string modId, int load, T contract) where T : IModContract;

    /// <summary>
    /// Gives the contract of the type, or false and null when no load that is not hidden has published one. It is the
    /// question of whoever is no load of a mod.
    /// </summary>
    bool TryGet<T>(out T? contract) where T : class, IModContract;

    /// <summary>
    /// The same for a load of a mod that asks. One that is hidden runs on beside the loads that come, and it may run
    /// on for good: it gets what it would have got before they came, from another hidden load too, and nothing of
    /// theirs. The same holds for its last code, which runs behind <see cref="RevokeAll(string, int)"/>.
    /// </summary>
    bool TryGet<T>(string modId, int load, out T? contract) where T : class, IModContract;

    /// <summary>
    /// Drops the contracts of every load of the mod. They hold its load context, so this comes before the unload
    /// of the context.
    /// </summary>
    void RevokeAll(string modId);

    /// <summary>The same for one load. The entries of the others stay.</summary>
    void RevokeAll(string modId, int load);

    /// <summary>
    /// Says that a change of the mods begins: what a load publishes anew from here on came with it, and a hidden load is
    /// not given that. Whoever hides calls it once for a change, before the first <see cref="Hide"/>. The store cannot
    /// tell by itself where a change begins, because a load whose <see cref="Show"/> has failed is hidden still.
    /// </summary>
    void BeginHiding();

    /// <summary>
    /// Hides a load that is about to leave. What it still publishes is hidden too.
    /// </summary>
    void Hide(string modId, int load);

    /// <summary>
    /// Takes <see cref="Hide"/> back: the load stays after all, and its entries answer as before.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// An entry of another load answers for one of its contract types: that one has to be revoked first. Nothing
    /// is changed then.
    /// </exception>
    void Show(string modId, int load);
}
