using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Bus;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Distribution;
using DualFrontier.Contracts.Modding;
using DualFrontier.Contracts.Sdk;
using DualFrontier.Core.Bus;
using DualFrontier.Core.Diagnostics;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Modding;

namespace DualFrontier.Application.Modding;

/// <summary>
/// The <see cref="IModApi"/> of one load of a mod. Registrations go into its unit in
/// <see cref="ModRegistry"/> and to <see cref="IModContractStore"/>; events go to the managed bus behind the
/// capability gate. The instance keeps what must be undone when the load leaves: the subscriptions and the
/// managed stores.
///
/// <para>
/// A mod cannot cast its <see cref="IModApi"/> to this type, because it cannot name an internal
/// type of an assembly it does not reference (MOD_OS_ARCHITECTURE section 4.5, cast prevention).
/// </para>
/// </summary>
internal sealed class RestrictedModApi : IModApi
{
    private readonly string _modId;
    private readonly ModManifest _manifest;
    private readonly ModRegistry _registry;
    private readonly ModSubScheduler _unit;
    private readonly IModContractStore _contractStore;
    private readonly IGameServices _services;
    private readonly KernelCapabilityRegistry _kernelCapabilities;
    private readonly RestrictedFieldApi? _fieldsApi;
    private readonly SystemExecutionContext? _ownContext;
    private readonly EngineLog _log;
    private readonly List<(IEventBus Bus, Action Unsubscribe)> _subscriptions = new();

    private readonly Dictionary<Type, IManagedStore> _managedStores = new();

    /// <summary>What the mod may still do, in the order a mod goes through it.</summary>
    private enum Stage
    {
        Registering,
        Running,
        Released,
    }

    // Written on the thread of the pipeline, read by any thread that runs code of the mod.
    private volatile Stage _stage = Stage.Registering;

    /// <summary>
    /// Creates the API of one load of the mod <paramref name="modId"/>. The caller issues it to the unit
    /// (<see cref="ModSubScheduler.Api"/>).
    /// </summary>
    /// <param name="modId">Owner of everything registered through this instance.</param>
    /// <param name="manifest">Its declared capabilities drive the publish and subscribe gate.</param>
    /// <param name="registry">Receives components, systems and world seeders.</param>
    /// <param name="unit">The unit of the load, open in <paramref name="registry"/>.</param>
    /// <param name="contractStore">Receives published contracts.</param>
    /// <param name="services">Holds the bus that events go to.</param>
    /// <param name="kernelCapabilities">Ledger that says which mod owns an event type.</param>
    /// <param name="fieldRegistry">Field storage; without it <see cref="Fields"/> is null.</param>
    /// <param name="ownContext">
    /// The context of handlers that no system of the mod subscribes. Without it such a handler has no
    /// owner, and its fault counts as one of the engine; only a test leaves it out.
    /// </param>
    /// <param name="log">Receives what the mod logs; null means the log of the process.</param>
    internal RestrictedModApi(
        string modId,
        ModManifest manifest,
        ModRegistry registry,
        ModSubScheduler unit,
        IModContractStore contractStore,
        IGameServices services,
        KernelCapabilityRegistry kernelCapabilities,
        FieldRegistry? fieldRegistry = null,
        SystemExecutionContext? ownContext = null,
        EngineLog? log = null)
    {
        _modId = modId ?? throw new ArgumentNullException(nameof(modId));
        _manifest = manifest ?? throw new ArgumentNullException(nameof(manifest));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _unit = unit ?? throw new ArgumentNullException(nameof(unit));
        _contractStore = contractStore ?? throw new ArgumentNullException(nameof(contractStore));
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _kernelCapabilities = kernelCapabilities ?? throw new ArgumentNullException(nameof(kernelCapabilities));

        _ownContext = ownContext;
        _log = log ?? EngineLog.Shared;
        _fieldsApi = fieldRegistry is null
            ? null
            : new RestrictedFieldApi(fieldRegistry, _modId, _manifest.Capabilities.Required);
    }

    /// <summary>The same for the unit of the id, which is opened as load 0 when there is none.</summary>
    internal RestrictedModApi(
        string modId,
        ModManifest manifest,
        ModRegistry registry,
        IModContractStore contractStore,
        IGameServices services,
        KernelCapabilityRegistry kernelCapabilities,
        FieldRegistry? fieldRegistry = null,
        SystemExecutionContext? ownContext = null,
        EngineLog? log = null)
        : this(
            modId, manifest, registry,
            (registry ?? throw new ArgumentNullException(nameof(registry))).GetOrCreateSubScheduler(modId),
            contractStore, services, kernelCapabilities, fieldRegistry, ownContext, log)
    {
    }

    /// <summary>
    /// Number of live subscriptions, for tests of the cleanup.
    /// </summary>
    internal int SubscriptionCount => _subscriptions.Count;

    /// <summary>
    /// Ends the time in which the mod may register components, systems and world seeders. A later
    /// registration would take effect in the next <c>Apply</c>, which belongs to other mods and
    /// would be refused for it.
    /// </summary>
    internal void EndRegistration() => _stage = Stage.Running;

    /// <summary>
    /// Ends every use of this API that would leave something of the mod in the host. The unload
    /// steps take each kind of registration out once, so what came after them would stay.
    /// </summary>
    internal void Close() => _stage = Stage.Released;

    private void RequireRegistering([CallerMemberName] string member = "")
    {
        RequireNotReleased(member);
        if (_stage != Stage.Registering)
        {
            throw new InvalidOperationException(
                $"Mod '{_modId}' called {member} after its Initialize had ended. A mod registers " +
                "components, systems and world seeders while Initialize runs (MOD_OS_ARCHITECTURE " +
                "section 4.1, registration semantics).");
        }
    }

    private void RequireNotReleased([CallerMemberName] string member = "")
    {
        if (_stage == Stage.Released)
        {
            throw new InvalidOperationException(
                $"Mod '{_modId}' called {member} after the host had released it. Its unload has " +
                "begun, and nothing it adds would be taken out again (MOD_OS_ARCHITECTURE " +
                "section 4.1, registration semantics).");
        }
    }

    /// <inheritdoc />
    public void RegisterComponent<T>() where T : unmanaged, IComponent
    {
        RequireRegistering();
        _registry.RegisterComponent(_unit, typeof(T));
    }

    /// <inheritdoc />
    public void RegisterManagedComponent<T>() where T : class, IComponent
    {
        RequireRegistering();
        if (!typeof(T).IsDefined(typeof(ManagedStorageAttribute), inherit: false))
        {
            throw new InvalidOperationException(
                $"[MOD REGISTRY ERROR] Mod '{_modId}' attempted to register Path β " +
                $"managed component '{typeof(T).FullName}' without the " +
                $"[ManagedStorage] attribute. " +
                $"(ValidationErrorKind.MissingManagedStorageAttribute) " +
                $"Add the attribute to the class declaration: " +
                $"[ManagedStorage] public class {typeof(T).Name} : IComponent ");
        }

        if (_managedStores.ContainsKey(typeof(T)))
            return;

        _managedStores[typeof(T)] = new ManagedStore<T>(_modId);

        _registry.RegisterComponent(_unit, typeof(T));
    }

    /// <summary>
    /// Returns the <see cref="ManagedStore{T}"/> for this mod, or null if
    /// <typeparamref name="T"/> was not registered via
    /// <see cref="RegisterManagedComponent{T}"/>.
    /// </summary>
    internal ManagedStore<T>? GetManagedStore<T>() where T : class, IComponent
    {
        return _managedStores.TryGetValue(typeof(T), out IManagedStore? store)
            ? store as ManagedStore<T>
            : null;
    }

    /// <summary>
    /// Empties and drops every managed store of this mod. A store that a system still holds is
    /// empty afterwards, so it keeps no component of the mod alive.
    /// </summary>
    internal void ClearManagedStores()
    {
        foreach (IManagedStore store in _managedStores.Values)
            store.Clear();
        _managedStores.Clear();
    }

    /// <inheritdoc />
    public void RegisterSystem<T>() where T : class
    {
        RequireRegistering();
        _registry.RegisterSystem(_unit, typeof(T));
    }

    /// <inheritdoc />
    public void RegisterSystem<T>(Func<ISystemServices, T> factory) where T : class
    {
        RequireRegistering();
        _registry.RegisterSystem(_unit, factory);
    }

    /// <inheritdoc />
    public void RegisterWorldSeeder(Action<ISystemContext> seed)
    {
        RequireRegistering();
        _registry.RegisterWorldSeeder(_unit, seed);
    }

    /// <summary>
    /// The managed event bus. Every getter of <see cref="IGameServices"/> returns the same bus, so
    /// the choice of getter carries no meaning.
    /// </summary>
    private IEventBus ManagedBus => _services.Pawns;

    /// <inheritdoc />
    public void Publish<T>(T evt) where T : IEvent
    {
        if (evt is null) throw new ArgumentNullException(nameof(evt));
        RequireNotReleased();

        EnforceCapability("publish", typeof(T));

        if (_ownContext is not null && SystemExecutionContext.Current is null && IsQueued(typeof(T)))
            PublishInOwnContext(evt);
        else
            ManagedBus.Publish(evt);
    }

    /// <summary>
    /// The bus drops a queued event with the load that published it, and learns the load from the context that is
    /// current. The context is lent to such an event alone: the handlers of any other run inside the call, and one
    /// that has no context of its own would find itself in that of the publisher.
    /// </summary>
    // A method of its own, because the delegate would cost every Publish an allocation.
    private void PublishInOwnContext<T>(T evt) where T : IEvent => RunAs(_ownContext, () => ManagedBus.Publish(evt));

    private static bool IsQueued(Type eventType)
        => eventType.IsDefined(typeof(DeferredAttribute), inherit: false);

    /// <inheritdoc />
    public void Subscribe<T>(Action<T> handler) where T : IEvent
    {
        if (handler is null) throw new ArgumentNullException(nameof(handler));
        RequireNotReleased();

        EnforceCapability("subscribe", typeof(T));

        IEventBus bus = ManagedBus;

        // What runs now may be nothing at all, as in IMod.Initialize, a system of another mod that called into
        // this one, or another load of this mod. The handler is this load's all the same, and so is its fault.
        SystemExecutionContext? running = SystemExecutionContext.Current;
        SystemExecutionContext? captured =
            running is null || running.ModId != _modId || running.ModLoad != _unit.Load
                ? _ownContext ?? running
                : running;
        Action<T> wrapped = captured is null
            ? handler
            : evt =>
            {
                // The handler runs in the context of its own mod, never in the publisher's:
                // whatever reads Current during the delivery, a nested Subscribe or the fault
                // routing, must see the subscribing mod. A synchronous delivery arrives with the
                // publisher's context active, and PushContext refuses to nest, hence the swap.
                SystemExecutionContext? publisher = SystemExecutionContext.Current;
                if (publisher is not null)
                    SystemExecutionContext.PopContext();

                SystemExecutionContext.PushContext(captured);
                try
                {
                    handler(evt);
                }
                finally
                {
                    SystemExecutionContext.PopContext();
                    if (publisher is not null)
                        SystemExecutionContext.PushContext(publisher);
                }
            };

        RunAs(captured, () => bus.Subscribe(wrapped));
        _subscriptions.Add((bus, () => bus.Unsubscribe(wrapped)));
    }

    /// <summary>
    /// Calls the bus with <paramref name="owner"/> as the current context, because the bus notes the current one as
    /// the owner of what it is given.
    /// </summary>
    private static void RunAs(SystemExecutionContext? owner, Action call)
    {
        SystemExecutionContext? running = SystemExecutionContext.Current;
        if (ReferenceEquals(owner, running))
        {
            call();
            return;
        }

        if (running is not null)
            SystemExecutionContext.PopContext();
        SystemExecutionContext.PushContext(owner!);
        try
        {
            call();
        }
        finally
        {
            SystemExecutionContext.PopContext();
            if (running is not null)
                SystemExecutionContext.PushContext(running);
        }
    }

    /// <inheritdoc />
    public void PublishContract<T>(T contract) where T : IModContract
    {
        if (contract is null) throw new ArgumentNullException(nameof(contract));
        RequireNotReleased();
        _contractStore.Publish<T>(_modId, _unit.Load, contract);
    }

    /// <inheritdoc />
    public bool TryGetContract<T>(out T? contract) where T : class, IModContract
        => _contractStore.TryGet<T>(_modId, _unit.Load, out contract);

    /// <inheritdoc />
    public IReadOnlySet<string> GetKernelCapabilities() => _kernelCapabilities.Capabilities;

    /// <inheritdoc />
    public ModManifest GetOwnManifest() => _manifest;

    /// <inheritdoc />
    public ScenarioConfig? Scenario => _registry.Scenario;

    /// <inheritdoc />
    public void Log(ModLogLevel level, string message)
        => _log.Write(LevelOf(level), _modId, message, stream: EngineLogStream.Output);

    private static EngineLogLevel LevelOf(ModLogLevel level) => level switch
    {
        ModLogLevel.Debug => EngineLogLevel.Debug,
        ModLogLevel.Warning => EngineLogLevel.Warning,
        ModLogLevel.Error => EngineLogLevel.Error,
        _ => EngineLogLevel.Info,
    };

    /// <inheritdoc />
    public IModFieldApi? Fields => _fieldsApi;

    /// <inheritdoc />
    public IModComputePipelineApi? ComputePipelines => null;

    /// <summary>
    /// Removes every subscription made through <see cref="Subscribe{T}"/> from the bus.
    /// </summary>
    internal void UnsubscribeAll()
    {
        foreach ((IEventBus _, Action unsubscribe) in _subscriptions)
            unsubscribe();
        _subscriptions.Clear();
    }

    private void EnforceCapability(string verb, Type eventType)
    {
        // A mod needs no capability for a type it owns (MOD_OS_ARCHITECTURE section 3.6, hybrid
        // enforcement).
        if (_kernelCapabilities.Owns($"mod.{_modId}", _unit.Load, eventType.FullName!))
            return;

        // The token names the owner of the event type. An event type that no mod registered
        // counts as the kernel's.
        string owner = _kernelCapabilities.OwnerOf(eventType.FullName!) ?? "kernel";
        string token = $"{owner}.{verb}:{eventType.FullName}";

        if (_manifest.Capabilities.IsEmpty)
        {
            _log.Write(
                EngineLogLevel.Warning, _modId,
                $"{verb} of '{eventType.FullName}' is allowed without a " +
                "capability, because the manifest declares no capabilities at all " +
                "(MOD_OS_ARCHITECTURE section 3.6, hybrid enforcement). Once it declares one, it " +
                "must declare this one too.",
                stream: EngineLogStream.Output);
            return;
        }

        if (!_manifest.Capabilities.RequiresCapability(token))
            throw new CapabilityViolationException(
                $"Mod '{_modId}' attempted to {verb} '{eventType.FullName}' " +
                $"without declaring capability '{token}'.");
    }
}
