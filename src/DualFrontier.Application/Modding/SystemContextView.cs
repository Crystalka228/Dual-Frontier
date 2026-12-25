using System;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Application.Bridge;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Modding;
using DualFrontier.Contracts.Sdk;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;

namespace DualFrontier.Application.Modding;

/// <summary>
/// The <see cref="ISystemContext"/> of one system. It is made once and reused for every tick, so a
/// tick allocates nothing for it.
///
/// <para>
/// The world is that of the <see cref="SystemExecutionContext"/> the caller runs in, and access
/// outside of one throws. Events go through the API of the mod, which checks the capability and
/// keeps the subscription for the unload. A mod sees only the wrappers of the Contracts assembly,
/// never an object of <c>Core.Interop</c>.
/// </para>
/// </summary>
internal sealed class SystemContextView : ISystemContext, IWriteBatchCapability
{
    private readonly ModRegistry _registry;
    private readonly string _modId;
    private readonly Func<long> _currentTick;

    // Taken once: looked up at each call, a system that outlived its mod would find the API of the
    // next mod loaded under the id.
    private readonly RestrictedModApi? _api;

    private readonly string? _systemName;
    private readonly SystemAccessAttribute? _declared;

    private volatile bool _worldClosed;

    /// <param name="registry">Finds the presentation.</param>
    /// <param name="unit">The load that gets the view, with its API issued.</param>
    /// <param name="currentTick">The tick of the simulation.</param>
    /// <param name="system">
    /// The system the view is for; it may touch what its <see cref="SystemAccessAttribute"/> declares. Null
    /// for a seeder, which runs alone before the first tick and declares nothing.
    /// </param>
    internal SystemContextView(ModRegistry registry, ModSubScheduler unit, Func<long> currentTick, Type? system)
        : this(registry, (unit ?? throw new ArgumentNullException(nameof(unit))).ModId, unit.Api, currentTick, system)
    {
    }

    /// <summary>The same for the unit of an id. Without one, the view has a world and no events.</summary>
    internal SystemContextView(ModRegistry registry, string modId, Func<long> currentTick, Type? system)
        : this(
            registry, modId, (registry ?? throw new ArgumentNullException(nameof(registry))).GetModApi(modId),
            currentTick, system)
    {
    }

    private SystemContextView(
        ModRegistry registry, string modId, RestrictedModApi? api, Func<long> currentTick, Type? system)
    {
        if (system is not null)
        {
            _systemName = system.FullName;
            _declared = (SystemAccessAttribute?)Attribute.GetCustomAttribute(
                    system, typeof(SystemAccessAttribute), inherit: false)
                ?? throw new ArgumentException($"System '{_systemName}' carries no [SystemAccess].", nameof(system));
        }

        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _modId = modId ?? throw new ArgumentNullException(nameof(modId));
        _currentTick = currentTick ?? throw new ArgumentNullException(nameof(currentTick));
        _api = api;
    }

    private NativeWorld World
        => _worldClosed
            ? throw new InvalidOperationException(
                $"The context a world seeder of mod '{_modId}' was given ends with the seeding. A system uses its own.")
            : (SystemExecutionContext.Current
                ?? throw new InvalidOperationException(
                    "ISystemContext world access outside an active scheduler context."))
                .NativeWorld;

    /// <summary>
    /// Ends the world access of a view that is held to no declaration. Kept by the mod, it would take a system
    /// past the check.
    /// </summary>
    internal void CloseWorld() => _worldClosed = true;

    public long CurrentTick => _currentTick();

    // ---- Entity lifecycle ----

    public EntityId CreateEntity() => World.CreateEntity();

    public void DestroyEntity(EntityId id)
    {
        // The kernel refuses a destroy in silence while a span or a write batch is live. Spans can be
        // counted from here and batches cannot, so for a batch the rule is the caller's to keep
        // (ISystemContext.DestroyEntity).
        NativeWorld world = World;
        int activeSpans = world.ActiveSpanCount();
        if (activeSpans > 0)
        {
            throw new InvalidOperationException(
                $"DestroyEntity({id}) called while {activeSpans} span(s) are live on the world. " +
                "The native side would silently reject the destroy and the entity would stay alive. " +
                "Release every SpanScope (and WriteScope) before destroying — read first, then mutate.");
        }

        world.DestroyEntity(id);
    }

    public bool IsEntityAlive(EntityId id) => World.IsAlive(id);

    // ---- What the system declared ----

    // The scheduler puts two systems into one phase, on two threads, because of what they declare. An access
    // that is not declared is a race with a system that does declare it.
    private void RequireRead<T>()
    {
        if (_declared is not null && !Holds(_declared.Writes, typeof(T)) && !Holds(_declared.Reads, typeof(T)))
            throw Undeclared("reads", typeof(T));
    }

    private void RequireWrite<T>()
    {
        if (_declared is not null && !Holds(_declared.Writes, typeof(T)))
            throw Undeclared("writes", typeof(T));
    }

    private static bool Holds(Type[] declared, Type component)
    {
        foreach (Type type in declared)
        {
            if (ReferenceEquals(type, component)) return true;
        }
        return false;
    }

    private CapabilityViolationException Undeclared(string does, Type component)
        => new($"System '{_systemName}' of mod '{_modId}' {does} '{component.FullName}', and its [SystemAccess] " +
               $"does not declare that. Add the component to '{does}'.");

    // ---- Component access: per-id ----

    public bool TryGetComponent<T>(EntityId id, out T value) where T : unmanaged, IComponent
    {
        RequireRead<T>();
        return World.TryGetComponent<T>(id, out value);
    }

    public bool HasComponent<T>(EntityId id) where T : unmanaged, IComponent
    {
        RequireRead<T>();
        return World.HasComponent<T>(id);
    }

    public T GetComponent<T>(EntityId id) where T : unmanaged, IComponent
    {
        RequireRead<T>();
        return World.GetComponent<T>(id);
    }

    // ---- Component access: bulk (allocation-free scopes) ----

    public SpanScope<T> AcquireSpan<T>() where T : unmanaged, IComponent
    {
        RequireRead<T>();
        SpanLease<T> lease = World.AcquireSpan<T>();
        // Versions is indexed by entity, not in step with Span and Indices; the enumerator of
        // SpanScope looks it up through the index (K-L22).
        return new SpanScope<T>(lease, lease.Span, lease.Indices, lease.Versions);
    }

    public WriteScope<T> BeginBatch<T>() where T : unmanaged, IComponent
    {
        RequireWrite<T>();
        return new WriteScope<T>(this, World.BeginBatch<T>());
    }

    // ---- String interning ----

    public StringHandle InternString(string content) => World.InternHandle(content);

    public string? Resolve(StringHandle handle) => World.Resolve(handle);

    // ---- Composites ----

    public CompositeHandle<T> CreateComposite<T>() where T : unmanaged
        => new CompositeHandle<T>(World.CreateComposite<T>().CompositeId);

    public bool CompositeAdd<T>(CompositeHandle<T> composite, EntityId entity, T value) where T : unmanaged
        => World.GetComposite<T>(composite.CompositeId).Add(entity, value);

    public bool CompositeTryGetAt<T>(CompositeHandle<T> composite, EntityId entity, int index, out T value) where T : unmanaged
        => World.GetComposite<T>(composite.CompositeId).TryGetAt(entity, index, out value);

    public int CompositeCountFor<T>(CompositeHandle<T> composite, EntityId entity) where T : unmanaged
        => World.GetComposite<T>(composite.CompositeId).CountFor(entity);

    public bool CompositeClearFor<T>(CompositeHandle<T> composite, EntityId entity) where T : unmanaged
        => World.GetComposite<T>(composite.CompositeId).ClearFor(entity);

    // ---- Presentation ----

    public void SetAmbientTint(float r, float g, float b, float strength)
        => _registry.RequirePresentationSink().SetAmbientTint(r, g, b, strength);

    /// <inheritdoc />
    public void ShowEntitySprite(EntityId entity, float x, float y)
        => _registry.RequirePresentationSink().ShowEntitySprite(entity, x, y);

    /// <inheritdoc />
    public void MoveEntitySprite(EntityId entity, float x, float y)
        => _registry.RequirePresentationSink().MoveEntitySprite(entity, x, y);

    /// <inheritdoc />
    public void HideEntitySprite(EntityId entity)
        => _registry.RequirePresentationSink().HideEntitySprite(entity);

    // ---- Events ----

    public void Publish<T>(T evt) where T : IEvent => RequireApi().Publish(evt);

    public void Subscribe<T>(Action<T> handler) where T : IEvent => RequireApi().Subscribe(handler);

    private RestrictedModApi RequireApi()
        => _api
           ?? throw new InvalidOperationException(
               $"ISystemContext events require the mod API for '{_modId}', which is not registered.");

    // ---- What WriteScope calls ----

    bool IWriteBatchCapability.Update<T>(object batch, EntityId entity, T value)
        => ((WriteBatch<T>)batch).Update(entity, value);

    bool IWriteBatchCapability.Add<T>(object batch, EntityId entity, T value)
        => ((WriteBatch<T>)batch).Add(entity, value);

    bool IWriteBatchCapability.Remove<T>(object batch, EntityId entity)
        => ((WriteBatch<T>)batch).Remove(entity);

    int IWriteBatchCapability.Flush<T>(object batch)
        => ((WriteBatch<T>)batch).Flush();

    void IWriteBatchCapability.Cancel<T>(object batch)
        => ((WriteBatch<T>)batch).Cancel();
}
