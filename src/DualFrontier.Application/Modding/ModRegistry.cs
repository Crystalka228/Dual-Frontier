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
/// Holds what the mods registered through <see cref="RestrictedModApi"/>, one <see cref="ModSubScheduler"/>
/// for each load of a mod, next to the core systems. The dependency graph and the scheduler metadata are built
/// from it.
///
/// <para>
/// A member that takes an id means the unit of the id that is neither hidden nor closed. While a mod is exchanged
/// there can be two of them, and then only a unit says which load is meant, so a question by id throws.
/// </para>
///
/// <para>
/// Not thread-safe: it changes only on the thread that applies or unloads mods, while the
/// simulation is stopped.
/// </para>
/// </summary>
internal sealed class ModRegistry : IManagedStorageResolver
{
    private readonly List<SystemRegistration> _coreSystems = new();

    // In the order they were opened, which is the order of the mods in the graph.
    private readonly List<ModSubScheduler> _units = new();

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

    // ---- Units ----

    /// <summary>
    /// Opens the unit of a load. A unit of another load of the mod may be there already.
    /// </summary>
    internal ModSubScheduler Open(string modId, int load)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        foreach (ModSubScheduler existing in _units)
        {
            if (existing.ModId == modId && existing.Load == load)
            {
                throw new InvalidOperationException(
                    $"[MOD REGISTRY ERROR] Load {load} of mod '{modId}' has a unit already.");
            }
        }

        var unit = new ModSubScheduler(modId, load);
        _units.Add(unit);
        return unit;
    }

    /// <summary>
    /// Takes out what the load registered, but its systems: they give no node to a graph from now on and are
    /// disposed by <see cref="TearDown"/>, before which the unit stays findable for it.
    /// </summary>
    internal void Close(ModSubScheduler unit)
    {
        if (unit is null) throw new ArgumentNullException(nameof(unit));
        unit.Close();
    }

    /// <summary>Disposes the systems of the load and forgets its unit.</summary>
    internal void TearDown(ModSubScheduler unit)
    {
        if (unit is null) throw new ArgumentNullException(nameof(unit));
        unit.Teardown();
        _units.Remove(unit);
    }

    /// <summary>
    /// Hides a load that is about to leave: it blocks no claim, gives no system to
    /// <see cref="GetAllSystems"/> and is passed over by the questions by id. Nothing of it is changed.
    /// </summary>
    internal void Hide(ModSubScheduler unit)
    {
        if (unit is null) throw new ArgumentNullException(nameof(unit));
        unit.IsHidden = true;
    }

    /// <summary>Takes <see cref="Hide"/> back: the load stays after all.</summary>
    internal void Show(ModSubScheduler unit)
    {
        if (unit is null) throw new ArgumentNullException(nameof(unit));
        unit.IsHidden = false;
    }

    /// <summary>The units that are neither hidden nor closed, in the order they were opened.</summary>
    internal IReadOnlyList<ModSubScheduler> UnitsInForce()
    {
        var inForce = new List<ModSubScheduler>(_units.Count);
        foreach (ModSubScheduler unit in _units)
        {
            if (IsInForce(unit))
                inForce.Add(unit);
        }
        return inForce;
    }

    private static bool IsInForce(ModSubScheduler unit) => !unit.IsHidden && !unit.IsClosed;

    private ModSubScheduler? UnitOf(string modId)
    {
        ModSubScheduler? found = null;
        foreach (ModSubScheduler unit in _units)
        {
            if (unit.ModId != modId || !IsInForce(unit))
                continue;
            if (found is not null)
            {
                throw new InvalidOperationException(
                    $"[MOD REGISTRY ERROR] Mod '{modId}' has the loads {found.Load} and {unit.Load} here, and its " +
                    "id does not say which one is meant: ask by unit.");
            }
            found = unit;
        }
        return found;
    }

    private List<ModSubScheduler> EveryUnitOf(string modId)
    {
        var units = new List<ModSubScheduler>();
        foreach (ModSubScheduler unit in _units)
        {
            if (unit.ModId == modId)
                units.Add(unit);
        }
        return units;
    }

    // Nobody would dispose a system that a unit took in behind its teardown.
    private void RequireOpen(ModSubScheduler unit)
    {
        if (unit is null) throw new ArgumentNullException(nameof(unit));
        if (unit.IsClosed || !_units.Contains(unit))
        {
            throw new InvalidOperationException(
                $"[MOD REGISTRY ERROR] Load {unit.Load} of mod '{unit.ModId}' has left, so nothing can be " +
                "registered for it.");
        }
    }

    // ---- World seeders ----

    /// <summary>
    /// Queues a world seeder, to run once after the graph is rebuilt.
    /// <c>ParallelSystemScheduler.RunOutsideGraph</c> says why a seeder is not a system.
    /// </summary>
    internal void RegisterWorldSeeder(string modId, Action<ISystemContext> seed)
        => RegisterWorldSeeder(GetOrCreateSubScheduler(modId), seed);

    /// <inheritdoc cref="RegisterWorldSeeder(string, Action{ISystemContext})"/>
    internal void RegisterWorldSeeder(ModSubScheduler unit, Action<ISystemContext> seed)
    {
        RequireOpen(unit);
        unit.AddSeeder(seed);
    }

    /// <summary>
    /// Hands over the queued seeders of the units in force and empties their queues, so that a seeder runs once
    /// however many rebuilds follow.
    /// </summary>
    internal IReadOnlyList<(string ModId, Action<ISystemContext> Seed)> TakePendingSeeders()
    {
        var taken = new List<(string ModId, Action<ISystemContext> Seed)>();
        foreach (ModSubScheduler unit in UnitsInForce())
        {
            foreach (Action<ISystemContext> seed in unit.TakeSeeders())
                taken.Add((unit.ModId, seed));
        }
        return taken;
    }

    /// <summary>
    /// The world as a seeder of <paramref name="modId"/> sees it, held to no declaration. Its world members
    /// throw unless an execution context is pushed, and once the caller has closed it after the seeding.
    /// </summary>
    internal SystemContextView CreateSeederView(string modId)
        => new SystemContextView(this, modId, _tickSource, system: null);

    /// <inheritdoc cref="CreateSeederView(string)"/>
    internal SystemContextView CreateSeederView(ModSubScheduler unit)
        => new SystemContextView(this, unit, _tickSource, system: null);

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
            "RegisterSystem<T>(factory) requires ISystemServices -- call SetSystemServices first.");

    // ---- Components ----

    /// <summary>
    /// <see cref="RegisterComponent(ModSubScheduler, Type)"/> for the unit of the id, opened when there is none.
    /// </summary>
    public void RegisterComponent(string modId, Type componentType)
        => RegisterComponent(GetOrCreateSubScheduler(modId), componentType);

    /// <summary>
    /// Claims a component type for a load. Another load of the same mod does not stand in the way: one of the two
    /// is about to leave.
    /// </summary>
    /// <exception cref="InvalidOperationException">Another mod in force claims the type; both are named.</exception>
    internal void RegisterComponent(ModSubScheduler unit, Type componentType)
    {
        RequireOpen(unit);
        if (componentType is null) throw new ArgumentNullException(nameof(componentType));

        foreach (ModSubScheduler other in _units)
        {
            if (other.ModId != unit.ModId && IsInForce(other) && other.Claims(componentType))
            {
                throw new InvalidOperationException(
                    $"[MOD REGISTRY ERROR] Component '{componentType.FullName}' " +
                    $"is already registered by mod '{other.ModId}'. Mod '{unit.ModId}' cannot claim it.");
            }
        }

        unit.AddComponent(componentType);
    }

    /// <summary>
    /// A snapshot of <see cref="ModSubScheduler.ComponentTypes"/> of the unit of the id; empty when there is none.
    /// </summary>
    public IReadOnlyList<Type> ComponentTypesOf(string modId)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        return UnitOf(modId) is { } unit ? new List<Type>(unit.ComponentTypes) : Array.Empty<Type>();
    }

    // ---- Systems ----

    /// <summary>
    /// <see cref="RegisterSystem(ModSubScheduler, Type)"/> for the unit of the id, opened when there is none.
    /// </summary>
    public void RegisterSystem(string modId, Type systemType)
        => RegisterSystem(GetOrCreateSubScheduler(modId), systemType);

    /// <summary>
    /// Constructs a system for a load and takes it in. The type must carry both
    /// <see cref="SystemAccessAttribute"/> and <see cref="TickRateAttribute"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">It carries one of them not, or it is no system.</exception>
    internal void RegisterSystem(ModSubScheduler unit, Type systemType)
    {
        RequireOpen(unit);
        if (systemType is null) throw new ArgumentNullException(nameof(systemType));

        bool isSystemBase = RequireSystemShape(systemType);

        RequireSystemDeclarations(systemType);

        unit.AddSystem(isSystemBase
            ? CreateSystemInstance(systemType)
            : CreateContractAdapter(unit, WrapNewInstance(systemType), systemType));
    }

    /// <summary>
    /// A snapshot of the systems in force: core first, then those of the units in force, each in registration
    /// order, so that equal registrations give an equal graph.
    /// </summary>
    public IReadOnlyList<SystemRegistration> GetAllSystems() => SystemsOf(UnitsInForce());

    /// <summary>
    /// The core systems, then those of <paramref name="units"/> in the given order. A closed unit gives none. A
    /// hidden one gives its own: who names a unit means it.
    /// </summary>
    internal IReadOnlyList<SystemRegistration> SystemsOf(IReadOnlyList<ModSubScheduler> units)
    {
        if (units is null) throw new ArgumentNullException(nameof(units));

        var result = new List<SystemRegistration>(_coreSystems);
        foreach (ModSubScheduler unit in units)
        {
            if (unit.IsClosed)
                continue;
            foreach (SystemBase system in unit.Systems)
                result.Add(new SystemRegistration(system, SystemOrigin.Mod, unit.ModId));
        }
        return result;
    }

    // ---- By id ----

    /// <summary>
    /// Closes every unit of <paramref name="modId"/>. The systems are not disposed here;
    /// <see cref="RemoveSubScheduler"/> does that. Other mods are not touched.
    /// </summary>
    /// <param name="modId">Identifier of the mod to clear.</param>
    public void RemoveMod(string modId)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        foreach (ModSubScheduler unit in EveryUnitOf(modId))
            Close(unit);
    }

    /// <summary>
    /// Makes a mod's API reachable. Without it the managed stores of the mod do not resolve and its systems can
    /// neither publish nor subscribe.
    /// </summary>
    internal void RegisterRestrictedModApi(string modId, RestrictedModApi api)
    {
        if (api is null) throw new ArgumentNullException(nameof(api));
        GetOrCreateSubScheduler(modId).Api = api;
    }

    /// <summary>
    /// Drops a mod's API alone, for tests of the resolver. <see cref="RemoveMod"/> drops it with
    /// the rest.
    /// </summary>
    internal void UnregisterRestrictedModApi(string modId)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        if (UnitOf(modId) is { } unit)
            unit.Api = null;
    }

    /// <summary>
    /// The unit of <paramref name="modId"/>, opened as load 0 when there is none. A vanilla mod gets one
    /// like any other (K-L9).
    /// </summary>
    public ModSubScheduler GetOrCreateSubScheduler(string modId)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        return UnitOf(modId) ?? Open(modId, load: 0);
    }

    /// <summary>
    /// The unit of <paramref name="modId"/>, or <see langword="null"/> when it has none.
    /// </summary>
    public ModSubScheduler? TryGetSubScheduler(string modId)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        return UnitOf(modId);
    }

    /// <summary>
    /// Tears down every unit of <paramref name="modId"/>, closed and hidden ones too. False when the mod has
    /// none.
    /// </summary>
    public bool RemoveSubScheduler(string modId)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        List<ModSubScheduler> units = EveryUnitOf(modId);
        foreach (ModSubScheduler unit in units)
            TearDown(unit);
        return units.Count > 0;
    }

    /// <inheritdoc />
    public ManagedStore<T>? Resolve<T>(string modId) where T : class, IComponent
        => modId is null ? null : UnitOf(modId)?.Resolve<T>(modId);

    /// <summary>
    /// The API of <paramref name="modId"/>, or null when it is not registered.
    /// <see cref="SystemContextView"/> publishes and subscribes through it, which puts a system
    /// under the same capability gate as its mod.
    /// </summary>
    internal RestrictedModApi? GetModApi(string modId)
        => modId is null ? null : UnitOf(modId)?.Api;

    /// <summary>
    /// Registers a mod system that <paramref name="factory"/> builds. It is the way for a system
    /// whose constructor takes an argument; the overload that takes a <see cref="Type"/> needs a
    /// public parameterless constructor.
    /// </summary>
    internal void RegisterSystem<T>(string modId, Func<ISystemServices, T> factory) where T : class
        => RegisterSystem(GetOrCreateSubScheduler(modId), factory);

    /// <inheritdoc cref="RegisterSystem{T}(string, Func{ISystemServices, T})"/>
    internal void RegisterSystem<T>(ModSubScheduler unit, Func<ISystemServices, T> factory) where T : class
    {
        RequireOpen(unit);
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
            : CreateContractAdapter(unit, built, systemType);

        unit.AddSystem(instance);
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
    private SystemBase CreateContractAdapter(ModSubScheduler unit, object? sim, Type systemType)
    {
        if (sim is not ISimulationSystem)
        {
            throw new InvalidOperationException(
                $"[MOD REGISTRY ERROR] Construction of '{systemType.FullName}' " +
                "returned null or a non-ISimulationSystem instance.");
        }

        Type adapterType = typeof(SystemAdapter<>).MakeGenericType(systemType);
        return (SystemBase)Activator.CreateInstance(adapterType, sim, this, unit, _tickSource)!;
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
