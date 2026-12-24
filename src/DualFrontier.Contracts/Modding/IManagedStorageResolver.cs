using DualFrontier.Contracts.Core;

namespace DualFrontier.Contracts.Modding;

/// <summary>
/// Finds the <see cref="ManagedStore{T}"/> a mod has registered, so that a system reaches the managed components of
/// its mod through <c>SystemBase.ManagedStore&lt;T&gt;()</c>.
///
/// <para>
/// Two types of <c>DualFrontier.Application.Modding</c> implement it. <c>ModSubScheduler</c> answers for the one load
/// of a mod that it holds, and the execution context of a system carries that of its own load. <c>ModRegistry</c>
/// answers by the id of the mod, for a context that carries none.
/// </para>
///
/// <para>
/// It lies in Contracts because Core needs it and does not reference Application. Null means that the mod has not
/// registered the type.
/// </para>
/// </summary>
public interface IManagedStorageResolver
{
    /// <summary>
    /// Returns the <see cref="ManagedStore{T}"/> for the mod identified by
    /// <paramref name="modId"/>, or <c>null</c> if the mod has not registered
    /// <typeparamref name="T"/> via
    /// <c>IModApi.RegisterManagedComponent&lt;T&gt;</c>. Returns <c>null</c>
    /// for unknown <paramref name="modId"/>; Core-origin systems (whose modId
    /// is null) receive null at the SystemExecutionContext layer before this
    /// method is reached.
    /// </summary>
    ManagedStore<T>? Resolve<T>(string modId) where T : class, IComponent;
}
