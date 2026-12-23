using System;
using System.Reflection;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Core.Bus;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Interop;

namespace DualFrontier.Core.ECS;

/// <summary>
/// Base class of everything the scheduler runs. <see cref="Update"/> is called at
/// the cadence of the system's <c>[TickRate]</c>. Components live in
/// <see cref="NativeWorld"/>, systems talk through <see cref="Services"/>, and
/// managed class components are held per mod in <see cref="ManagedStore{T}"/>.
/// </summary>
public abstract class SystemBase
{
    /// <summary>
    /// Runs once per instance, before its first update. A system subscribes here.
    /// </summary>
    protected virtual void OnInitialize() { }

    /// <summary>
    /// The system's logic for one due tick.
    /// </summary>
    public abstract void Update(float delta);

    /// <summary>
    /// Runs when the system is removed. A system that subscribed in
    /// <see cref="OnInitialize"/> owes the unsubscribe here.
    /// </summary>
    protected virtual void OnDispose() { }

    /// <summary>
    /// Set by the first <see cref="Initialize"/> and never cleared, not even by
    /// <see cref="Dispose"/>: the scheduler initializes from its constructor and
    /// from every rebuild, and a second <see cref="OnInitialize"/> would repeat
    /// subscriptions and other one-time work. A reloaded mod gets new instances.
    /// </summary>
    private bool _initialized;

    /// <summary>
    /// Calls <see cref="OnInitialize"/> unless it has already run.
    /// </summary>
    internal void Initialize()
    {
        if (_initialized) return;
        _initialized = true;
        OnInitialize();
    }

    /// <summary>
    /// Calls <see cref="OnDispose"/>.
    /// </summary>
    internal void Dispose() => OnDispose();

    /// <summary>
    /// The <c>[SystemAccess]</c> declaration the scheduler and the dependency graph
    /// read: this type's own attribute. The adapter over an
    /// <c>ISimulationSystem</c> forwards the wrapped type's instead, because the
    /// generic adapter type carries none.
    /// </summary>
    internal virtual SystemAccessAttribute? AccessDeclaration
        => GetType().GetCustomAttribute<SystemAccessAttribute>(inherit: false);

    /// <summary>
    /// The <c>[TickRate]</c> declaration, found as <see cref="AccessDeclaration"/>
    /// is.
    /// </summary>
    internal virtual TickRateAttribute? TickRateDeclaration
        => GetType().GetCustomAttribute<TickRateAttribute>(inherit: false);

    /// <summary>
    /// What a report calls this system: the full name of its type. The adapter gives that of the wrapped type,
    /// which is the one its author knows.
    /// </summary>
    internal virtual string ReportedName => GetType().FullName ?? GetType().Name;

    /// <summary>
    /// The domain bus of the active scheduler context. Throws outside a context,
    /// on the renderer's thread for one, and when the scheduler was built without
    /// services.
    /// </summary>
    protected IGameServices Services
    {
        get
        {
            var ctx = SystemExecutionContext.Current
                ?? throw new InvalidOperationException(
                    "SystemBase.Services accessed outside an active scheduler context.");
            return ctx.Services
                ?? throw new InvalidOperationException(
                    "SystemBase.Services requested but the scheduler did not supply an IGameServices instance. " +
                    "Pass one to ParallelSystemScheduler's constructor.");
        }
    }

    /// <summary>
    /// Component storage (К-L11), reached through the active scheduler context.
    /// Throws outside one.
    /// </summary>
    protected NativeWorld NativeWorld
    {
        get
        {
            var ctx = SystemExecutionContext.Current
                ?? throw new InvalidOperationException(
                    "SystemBase.NativeWorld accessed outside an active scheduler context.");
            return ctx.NativeWorld;
        }
    }

    /// <summary>
    /// The owning mod's store for the managed class component
    /// <typeparamref name="T"/> (К-L3.1), or <c>null</c> when the context has no
    /// resolver, the system has no owning mod, or the mod did not register the
    /// type. Throws outside a scheduler context.
    /// </summary>
    /// <typeparam name="T">
    /// A class component with <c>[ManagedStorage]</c>, registered through
    /// <c>IModApi.RegisterManagedComponent</c>.
    /// </typeparam>
    protected ManagedStore<T>? ManagedStore<T>() where T : class, IComponent
    {
        var ctx = SystemExecutionContext.Current
            ?? throw new InvalidOperationException(
                "SystemBase.ManagedStore called outside an active scheduler context.");
        return ctx.ResolveManagedStore<T>();
    }
}
