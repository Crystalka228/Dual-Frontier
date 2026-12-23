using System;
using System.Collections.Generic;
using System.Reflection;
using DualFrontier.Application.Bridge;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Distribution;
using DualFrontier.Contracts.Modding;
using DualFrontier.Contracts.Sdk;
using DualFrontier.Contracts.Services;
using DualFrontier.Core.ECS;

namespace DualFrontier.Application.Modding;

/// <summary>
/// Holds what the mods registered through <see cref="RestrictedModApi"/>, by owning mod, next to
/// the core systems. The dependency graph and the scheduler metadata are built from it, and
/// <see cref="RemoveMod"/> takes out what one mod put in.
///
/// <para>
/// It also resolves a mod id to that mod's API, which is how a system reaches its managed stores
/// and the capability gate.
/// </para>
///
/// <para>
/// Not thread-safe: it changes only on the thread that applies or unloads mods, while the
/// simulation is stopped.
/// </para>
/// </summary>
internal sealed class ModRegistry : IManagedStorageResolver
{
    private readonly Dictionary<Type, string> _componentOwners = new();
    private readonly List<SystemRegistration> _coreSystems = new();
    private readonly List<SystemRegistration> _modSystems = new();

    private readonly Dictionary<string, RestrictedModApi> _restrictedModApis = new();

    // The sub-scheduler of a mod disposes the mod's systems when it leaves.
    private readonly Dictionary<string, ModSubScheduler> _modSubSchedulers = new();

    private ISystemServices? _systemServices;
    private Func<long> _tickSource = static () => 0L;

    private IPresentationSink? _presentationSink;

    /// <summary>
    /// Installs the sink that receives the presentation calls of mod systems. The composition root
    /// installs it once; a new sink replaces the old one.
    /// </summary>
    internal void SetPresentationSink(IPresentationSink sink)
        => _presentationSink = sink ?? throw new ArgumentNullException(nameof(sink));

    /// <summary>
    /// The installed presentation sink. A host without a renderer has none, and then a
    /// presentation call throws: a call that did nothing would leave the author looking for a
    /// picture that has no way to appear.
    /// </summary>
    internal IPresentationSink RequirePresentationSink()
        => _presentationSink
           ?? throw new InvalidOperationException(
               "ISystemContext presentation call with no presentation sink installed. " +
               "The composition root installs one via ModRegistry.SetPresentationSink; " +
               "a test exercising presentation must install a recording sink.");

    /// <summary>
    /// Replaces the list of core systems. Mod systems are not touched.
    /// </summary>
    /// <param name="coreSystems">Core system instances in their desired order.</param>
    public void SetCoreSystems(IReadOnlyList<SystemBase> coreSystems)
    {
        if (coreSystems is null)
            throw new ArgumentNullException(nameof(coreSystems));

        _coreSystems.Clear();
        foreach (SystemBase system in coreSystems)
        {
            _coreSystems.Add(new SystemRegistration(system, SystemOrigin.Core, ModId: null));
        }
    }

    /// <summary>
    /// Installs the services that a system factory receives.
    /// </summary>
    internal void SetSystemServices(ISystemServices services)
        => _systemServices = services ?? throw new ArgumentNullException(nameof(services));

    private readonly List<(string ModId, Action<ISystemContext> Seed)> _pendingSeeders = new();

    /// <summary>
    /// Queues a world seeder, to run once after the graph is rebuilt.
    /// <c>ParallelSystemScheduler.RunOutsideGraph</c> says why a seeder is not a system.
    /// </summary>
    internal void RegisterWorldSeeder(string modId, Action<ISystemContext> seed)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        if (seed is null) throw new ArgumentNullException(nameof(seed));
        _pendingSeeders.Add((modId, seed));
    }

    /// <summary>
    /// Hands over the queued seeders and empties the queue, so that a seeder runs once however
    /// many rebuilds follow.
    /// </summary>
    internal IReadOnlyList<(string ModId, Action<ISystemContext> Seed)> TakePendingSeeders()
    {
        if (_pendingSeeders.Count == 0)
            return Array.Empty<(string, Action<ISystemContext>)>();

        var taken = _pendingSeeders.ToArray();
        _pendingSeeders.Clear();
        return taken;
    }

    /// <summary>
    /// The world as a seeder of <paramref name="modId"/> sees it, held to no declaration. Its world members
    /// throw unless an execution context is pushed, and once the caller has closed it after the seeding.
    /// </summary>
    internal SystemContextView CreateSeederView(string modId)
        => new SystemContextView(this, modId, _tickSource, system: null);

    /// <summary>
    /// Installs the scenario of the distribution, which a mod reads through
    /// <c>IModApi.Scenario</c>. A host without a distribution has none.
    /// </summary>
    internal void SetScenario(ScenarioConfig? scenario) => Scenario = scenario;

    /// <summary>The distribution's scenario description, or null when the host has none.</summary>
    internal ScenarioConfig? Scenario { get; private set; }

    /// <summary>
    /// Installs the tick counter behind <c>ISystemContext.CurrentTick</c>. A system keeps the one
    /// that was installed when it was registered; without one the tick reads as zero.
    /// </summary>
    internal void SetTickSource(Func<long> tickSource)
        => _tickSource = tickSource ?? throw new ArgumentNullException(nameof(tickSource));

    /// <summary>
    /// Registers a core system that <paramref name="factory"/> builds from the installed services.
    /// </summary>
    public void RegisterSystem<T>(Func<ISystemServices, T> factory) where T : class
    {
        if (factory is null) throw new ArgumentNullException(nameof(factory));
        T instance = factory(RequireSystemServices());
        SystemBase asBase = instance as SystemBase
            ?? throw new InvalidOperationException(
                $"[MOD REGISTRY ERROR] The core factory produced '{instance.GetType().FullName}', " +
                "which is not a SystemBase. Core ISimulationSystem registration is a later-wave capability.");
        _coreSystems.Add(new SystemRegistration(asBase, SystemOrigin.Core, ModId: null));
    }

    /// <summary>Registers a core system that needs no service.</summary>
    public void RegisterSystem<T>() where T : class, new()
        => RegisterSystem<T>(static _ => new T());

    /// <summary>
    /// The core system instances in registration order.
    /// </summary>
    public IReadOnlyList<SystemBase> GetCoreSystemInstances()
    {
        var list = new List<SystemBase>(_coreSystems.Count);
        foreach (SystemRegistration reg in _coreSystems)
            list.Add(reg.Instance);
        return list;
    }

    /// <summary>
    /// What a mod's factory receives when the host installed no services. It refuses when a member
    /// is used and not when the mod registers, because most mods need no service and must not fail
    /// for one the host lacks.
    /// </summary>
    private sealed class UnprovidedSystemServices : ISystemServices
    {
        internal static readonly UnprovidedSystemServices Instance = new();

        public IPathfindingService Pathfinding
            => throw new InvalidOperationException(
                "[MOD REGISTRY ERROR] The host provides no pathfinding service. Pathfinding is " +
                "game content: build it in your mod and close over it in the " +
                "RegisterSystem<T>(Func<ISystemServices, T>) factory.");
    }

    private ISystemServices RequireSystemServices()
        => _systemServices ?? throw new InvalidOperationException(
            "RegisterSystem<T>(factory) requires ISystemServices — call SetSystemServices first.");

    /// <summary>
    /// Registers a component type as belonging to the given mod. Throws
    /// <see cref="InvalidOperationException"/> when the component is already
    /// owned by another mod, naming both parties.
    /// </summary>
    /// <param name="modId">Identifier of the owning mod.</param>
    /// <param name="componentType">Concrete component type to register.</param>
    public void RegisterComponent(string modId, Type componentType)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        if (componentType is null) throw new ArgumentNullException(nameof(componentType));

        if (_componentOwners.TryGetValue(componentType, out string? existing))
        {
            throw new InvalidOperationException(
                $"[MOD REGISTRY ERROR] Component '{componentType.FullName}' " +
                $"is already registered by mod '{existing}'. Mod '{modId}' cannot claim it.");
        }

        _componentOwners[componentType] = modId;
    }

    /// <summary>
    /// The component types <paramref name="modId"/> has claimed through
    /// <see cref="RegisterComponent"/>, ordered by <see cref="Type.FullName"/>.
    ///
    /// <para>
    /// The pipeline allocates native component ids in this order, and К-L4 wants that assignment
    /// deterministic. A dictionary promises no order.
    /// </para>
    ///
    /// <para>
    /// Unmanaged and managed component types come together; only the unmanaged ones take a native
    /// id, and the caller selects.
    /// </para>
    /// </summary>
    /// <param name="modId">Identifier of the owning mod.</param>
    public IReadOnlyList<Type> ComponentTypesOf(string modId)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));

        var claimed = new List<Type>();
        foreach (KeyValuePair<Type, string> pair in _componentOwners)
        {
            if (pair.Value == modId)
                claimed.Add(pair.Key);
        }

        claimed.Sort(static (a, b) => string.CompareOrdinal(a.FullName, b.FullName));
        return claimed;
    }

    /// <summary>
    /// Registers a system type as belonging to the given mod. The type must
    /// carry both <see cref="SystemAccessAttribute"/> and
    /// <see cref="TickRateAttribute"/>; otherwise an
    /// <see cref="InvalidOperationException"/> with a remediation hint is
    /// thrown and the mod is considered to have failed initialization.
    /// </summary>
    /// <param name="modId">Identifier of the owning mod.</param>
    /// <param name="systemType">Concrete system type to register.</param>
    public void RegisterSystem(string modId, Type systemType)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        if (systemType is null) throw new ArgumentNullException(nameof(systemType));

        bool isSystemBase = RequireSystemShape(systemType);

        RequireSystemDeclarations(systemType);

        SystemBase instance = isSystemBase
            ? CreateSystemInstance(systemType)
            : CreateContractAdapter(modId, WrapNewInstance(systemType), systemType);
        AddModSystem(modId, instance);
    }

    /// <summary>
    /// The registration drives the graph; the sub-scheduler disposes the system when the mod
    /// leaves. A system in the first alone would never get its <c>OnDispose</c>.
    /// </summary>
    private void AddModSystem(string modId, SystemBase instance)
    {
        _modSystems.Add(new SystemRegistration(instance, SystemOrigin.Mod, modId));
        GetOrCreateSubScheduler(modId).AddSystem(instance);
    }

    /// <summary>
    /// A snapshot of all registered systems: core first, then the mods', each in registration
    /// order, so that equal registrations give an equal graph.
    /// </summary>
    public IReadOnlyList<SystemRegistration> GetAllSystems()
    {
        var result = new List<SystemRegistration>(_coreSystems.Count + _modSystems.Count);
        foreach (SystemRegistration reg in _coreSystems)
            result.Add(reg);
        foreach (SystemRegistration reg in _modSystems)
            result.Add(reg);
        return result;
    }

    /// <summary>
    /// Takes out everything <paramref name="modId"/> registered: its API and managed stores, its
    /// systems, its component ownership and a seeder still in the queue. Other mods are not
    /// touched. The systems are not disposed here; <see cref="RemoveSubScheduler"/> does that.
    /// </summary>
    /// <param name="modId">Identifier of the mod to clear.</param>
    public void RemoveMod(string modId)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));

        if (_restrictedModApis.TryGetValue(modId, out RestrictedModApi? api))
        {
            api.ClearManagedStores();
            _restrictedModApis.Remove(modId);
        }

        _modSystems.RemoveAll(registration => registration.ModId == modId);

        var toRemove = new List<Type>();
        foreach (KeyValuePair<Type, string> pair in _componentOwners)
        {
            if (pair.Value == modId)
                toRemove.Add(pair.Key);
        }
        foreach (Type t in toRemove)
            _componentOwners.Remove(t);

        // Left in the queue, it would run at the next apply of some other mod.
        _pendingSeeders.RemoveAll(pending => pending.ModId == modId);
    }

    /// <summary>
    /// Makes a mod's API reachable by mod id. Without it the managed stores of the mod do not
    /// resolve and its systems can neither publish nor subscribe.
    /// </summary>
    internal void RegisterRestrictedModApi(string modId, RestrictedModApi api)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        if (api is null) throw new ArgumentNullException(nameof(api));
        _restrictedModApis[modId] = api;
    }

    /// <summary>
    /// Drops a mod's API alone, for tests of the resolver. <see cref="RemoveMod"/> drops it with
    /// the rest.
    /// </summary>
    internal void UnregisterRestrictedModApi(string modId)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        _restrictedModApis.Remove(modId);
    }

    /// <summary>
    /// The sub-scheduler of <paramref name="modId"/>, created on first use. A vanilla mod gets one
    /// like any other (К-L9).
    /// </summary>
    public ModSubScheduler GetOrCreateSubScheduler(string modId)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        if (!_modSubSchedulers.TryGetValue(modId, out ModSubScheduler? sub))
        {
            sub = new ModSubScheduler(modId);
            _modSubSchedulers[modId] = sub;
        }
        return sub;
    }

    /// <summary>
    /// The sub-scheduler of <paramref name="modId"/>, or <see langword="null"/> when it has none.
    /// </summary>
    public ModSubScheduler? TryGetSubScheduler(string modId)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        return _modSubSchedulers.TryGetValue(modId, out ModSubScheduler? sub) ? sub : null;
    }

    /// <summary>
    /// Removes the sub-scheduler of <paramref name="modId"/> and disposes its systems. False when
    /// the mod has none.
    /// </summary>
    public bool RemoveSubScheduler(string modId)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        if (_modSubSchedulers.TryGetValue(modId, out ModSubScheduler? sub))
        {
            sub.Teardown();
            _modSubSchedulers.Remove(modId);
            return true;
        }
        return false;
    }

    /// <inheritdoc />
    public ManagedStore<T>? Resolve<T>(string modId) where T : class, IComponent
    {
        if (modId is null) return null;
        return _restrictedModApis.TryGetValue(modId, out RestrictedModApi? api)
            ? api.GetManagedStore<T>()
            : null;
    }

    /// <summary>
    /// The API of <paramref name="modId"/>, or null when it is not registered.
    /// <see cref="SystemContextView"/> publishes and subscribes through it, which puts a system
    /// under the same capability gate as its mod.
    /// </summary>
    internal RestrictedModApi? GetModApi(string modId)
        => modId is not null && _restrictedModApis.TryGetValue(modId, out RestrictedModApi? api)
            ? api
            : null;

    /// <summary>
    /// Registers a mod system that <paramref name="factory"/> builds. It is the way for a system
    /// whose constructor takes an argument; the overload that takes a <see cref="Type"/> needs a
    /// public parameterless constructor.
    /// </summary>
    internal void RegisterSystem<T>(string modId, Func<ISystemServices, T> factory) where T : class
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        if (factory is null) throw new ArgumentNullException(nameof(factory));

        Type systemType = typeof(T);
        bool isSystemBase = RequireSystemShape(systemType);
        RequireSystemDeclarations(systemType);

        // No services installed is not an error here: a mod usually closes over what it built
        // itself. UnprovidedSystemServices refuses if the factory does ask the host.
        T built = factory(_systemServices ?? UnprovidedSystemServices.Instance);
        SystemBase instance = isSystemBase
            ? built as SystemBase ?? throw new InvalidOperationException(
                $"[MOD REGISTRY ERROR] The factory for '{systemType.FullName}' returned null.")
            : CreateContractAdapter(modId, built, systemType);

        AddModSystem(modId, instance);
    }

    /// <summary>
    /// Refuses a type that is not a system. True for a <c>SystemBase</c>, false for an
    /// <c>ISimulationSystem</c>, which needs an adapter.
    /// </summary>
    private static bool RequireSystemShape(Type systemType)
    {
        bool isSystemBase = typeof(SystemBase).IsAssignableFrom(systemType);
        bool isContract = typeof(ISimulationSystem).IsAssignableFrom(systemType);
        if (!isSystemBase && !isContract)
        {
            throw new InvalidOperationException(
                $"[MOD REGISTRY ERROR] Type '{systemType.FullName}' " +
                "does not derive from SystemBase and does not implement ISimulationSystem. " +
                "Use 'public sealed class MySystem : ISimulationSystem' for SDK mod systems.");
        }
        return isSystemBase;
    }

    /// <summary>
    /// Refuses a system without <c>[SystemAccess]</c>, which the scheduler needs for a context, or
    /// without <c>[TickRate]</c>, which it needs for the cadence. Here the author sees the cause.
    /// </summary>
    private static void RequireSystemDeclarations(Type systemType)
    {
        if (systemType.GetCustomAttribute<SystemAccessAttribute>(inherit: false) is null)
        {
            throw new InvalidOperationException(
                $"[MOD REGISTRY ERROR] System '{systemType.FullName}' " +
                "has no [SystemAccess] attribute. " +
                "Add: [SystemAccess(reads: new[]{typeof(...)}, writes: new[]{typeof(...)})]");
        }

        if (systemType.GetCustomAttribute<TickRateAttribute>(inherit: false) is null)
        {
            throw new InvalidOperationException(
                $"[MOD REGISTRY ERROR] System '{systemType.FullName}' " +
                "has no [TickRate] attribute. " +
                "Add: [TickRate(TickRates.NORMAL)] or another TickRates.* constant.");
        }
    }

    /// <summary>
    /// Wraps a mod system for the scheduler. The adapter type is generic in the system type, so
    /// that two systems stay two types for the duplicate check of <c>DependencyGraph</c>.
    /// </summary>
    private SystemBase CreateContractAdapter(string modId, object? sim, Type systemType)
    {
        if (sim is not ISimulationSystem)
        {
            throw new InvalidOperationException(
                $"[MOD REGISTRY ERROR] Construction of '{systemType.FullName}' " +
                "returned null or a non-ISimulationSystem instance.");
        }

        Type adapterType = typeof(SystemAdapter<>).MakeGenericType(systemType);
        return (SystemBase)Activator.CreateInstance(adapterType, sim, this, modId, _tickSource)!;
    }

    /// <summary>
    /// Constructs a system without arguments and turns the reflection failure into a message the
    /// author can act on.
    /// </summary>
    private static object? WrapNewInstance(Type systemType)
    {
        try
        {
            return Activator.CreateInstance(systemType);
        }
        catch (MissingMethodException ex)
        {
            throw new InvalidOperationException(
                $"[MOD REGISTRY ERROR] System '{systemType.FullName}' " +
                "requires a public parameterless constructor, or registration through the " +
                "IModApi.RegisterSystem<T>(Func<ISystemServices, T>) factory overload.",
                ex);
        }
    }

    private static SystemBase CreateSystemInstance(Type systemType)
    {
        try
        {
            object? instance = Activator.CreateInstance(systemType);
            if (instance is SystemBase system)
                return system;

            throw new InvalidOperationException(
                $"[MOD REGISTRY ERROR] Activator.CreateInstance('{systemType.FullName}') " +
                "returned null or a non-SystemBase instance.");
        }
        catch (MissingMethodException ex)
        {
            throw new InvalidOperationException(
                $"[MOD REGISTRY ERROR] System '{systemType.FullName}' " +
                "requires a public parameterless constructor, or registration through the " +
                "IModApi.RegisterSystem<T>(Func<ISystemServices, T>) factory overload.",
                ex);
        }
    }
}
