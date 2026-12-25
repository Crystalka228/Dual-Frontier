using System;
using System.Collections.Generic;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Modding;
using DualFrontier.Contracts.Sdk;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Modding;

namespace DualFrontier.Application.Modding;

/// <summary>
/// The unit of one load of a mod: what this load put into <see cref="ModRegistry"/>. While a mod is exchanged,
/// two units stand under its id, and either can leave without the other.
///
/// <para>
/// It disposes its systems together when the load leaves (K-L12) and schedules nothing: they run in the graph
/// all mods share. The shipped mods have one like any other (K-L9).
/// </para>
/// </summary>
public sealed class ModSubScheduler : IManagedStorageResolver
{
    private readonly string _modId;
    private readonly List<SystemBase> _systems = new();
    private readonly List<Type> _componentTypes = new();
    private readonly List<Action<ISystemContext>> _seeders = new();
    private readonly List<(string System, string Text)> _thrownInTeardown = new();

    /// <summary>A unit of a mod whose loads nobody counts; it is load 0.</summary>
    public ModSubScheduler(string modId)
        : this(modId, load: 0)
    {
    }

    internal ModSubScheduler(string modId, int load)
    {
        _modId = modId ?? throw new ArgumentNullException(nameof(modId));
        Load = load;
    }

    public string ModId => _modId;

    /// <summary>Which load of the mod this is.</summary>
    internal int Load { get; }

    /// <summary>
    /// The load is leaving for good. The unit keeps its systems until <see cref="Teardown"/>, and nothing else.
    /// </summary>
    internal bool IsClosed { get; private set; }

    /// <summary>
    /// The load is to leave when the change of the mods that is under way succeeds. The unit is kept whole, and
    /// the registry answers as if it were not there.
    /// </summary>
    internal bool IsHidden { get; set; }

    public IReadOnlyList<SystemBase> Systems => _systems;

    public int SystemCount => _systems.Count;

    /// <summary>
    /// The component types the load has claimed, ordered by <see cref="Type.FullName"/>. The pipeline allocates
    /// native component ids in this order, and K-L4 wants that assignment deterministic. Unmanaged and managed
    /// types come together; only the unmanaged ones take a native id, and the caller selects.
    /// </summary>
    internal IReadOnlyList<Type> ComponentTypes => _componentTypes;

    /// <summary>The API issued to this load; null until it is issued.</summary>
    internal RestrictedModApi? Api { get; set; }

    public void AddSystem(SystemBase system)
    {
        if (system is null) throw new ArgumentNullException(nameof(system));
        _systems.Add(system);
    }

    /// <summary>Notes a claim. A type the load has claimed already is not added again.</summary>
    internal void AddComponent(Type componentType)
    {
        if (componentType is null) throw new ArgumentNullException(nameof(componentType));
        if (Claims(componentType)) return;

        _componentTypes.Add(componentType);
        _componentTypes.Sort(static (a, b) => string.CompareOrdinal(a.FullName, b.FullName));
    }

    internal bool Claims(Type componentType) => _componentTypes.Contains(componentType);

    internal void AddSeeder(Action<ISystemContext> seed)
    {
        if (seed is null) throw new ArgumentNullException(nameof(seed));
        _seeders.Add(seed);
    }

    /// <summary>
    /// Hands over the queued seeders and empties the queue, so that a seeder runs once however many rebuilds
    /// follow.
    /// </summary>
    internal IReadOnlyList<Action<ISystemContext>> TakeSeeders()
    {
        Action<ISystemContext>[] taken = _seeders.ToArray();
        _seeders.Clear();
        return taken;
    }

    /// <summary>
    /// The managed store of this load. The id is not looked at: whoever holds the unit has said which load is
    /// meant, and the id would not.
    /// </summary>
    public ManagedStore<T>? Resolve<T>(string modId) where T : class, IComponent
        => Api?.GetManagedStore<T>();

    /// <summary>
    /// Empties the managed stores and drops the claims and the queued seeders. The systems stay, because their
    /// <c>OnDispose</c> is still to run.
    /// </summary>
    internal void Close()
    {
        IsClosed = true;
        _componentTypes.Clear();
        _seeders.Clear();
        Api?.ClearManagedStores();
    }

    /// <summary>
    /// Disposes every system and forgets it. A throw from one system does not keep the others from
    /// being disposed; <see cref="ThrownInTeardown"/> tells of it.
    /// </summary>
    public void Teardown()
    {
        foreach (SystemBase system in _systems)
        {
            try
            {
                system.Dispose();
            }
            catch (Exception ex)
            {
                _thrownInTeardown.Add((system.ReportedName, ExceptionText.Describe(ex)));
            }
        }
        _systems.Clear();
    }

    /// <summary>
    /// The systems whose <c>OnDispose</c> threw, each with the text of what it threw. Text alone: the exception can be
    /// of a type of the mod, and would hold its load context.
    /// </summary>
    internal IReadOnlyList<(string System, string Text)> ThrownInTeardown => _thrownInTeardown;
}
