using System;
using DualFrontier.Application.Bridge;
using DualFrontier.Contracts.Core;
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

    internal SystemContextView(ModRegistry registry, string modId, Func<long> currentTick)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _modId = modId ?? throw new ArgumentNullException(nameof(modId));
        _currentTick = currentTick ?? throw new ArgumentNullException(nameof(currentTick));
        _api = registry.GetModApi(modId);
    }

    private static NativeWorld World
        => (SystemExecutionContext.Current
            ?? throw new InvalidOperationException(
                "ISystemContext world access outside an active scheduler context."))
            .NativeWorld;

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

    // ---- Component access: per-id ----

    public bool TryGetComponent<T>(EntityId id, out T value) where T : unmanaged, IComponent
        => World.TryGetComponent<T>(id, out value);

    public bool HasComponent<T>(EntityId id) where T : unmanaged, IComponent
        => World.HasComponent<T>(id);

    public T GetComponent<T>(EntityId id) where T : unmanaged, IComponent
        => World.GetComponent<T>(id);

    // ---- Component access: bulk (allocation-free scopes) ----

    public SpanScope<T> AcquireSpan<T>() where T : unmanaged, IComponent
    {
        SpanLease<T> lease = World.AcquireSpan<T>();
        // Versions is indexed by entity, not in step with Span and Indices; the enumerator of
        // SpanScope looks it up through the index (K-L22).
        return new SpanScope<T>(lease, lease.Span, lease.Indices, lease.Versions);
    }

    public WriteScope<T> BeginBatch<T>() where T : unmanaged, IComponent
        => new WriteScope<T>(this, World.BeginBatch<T>());

    // ---- String interning ----

    public StringHandle InternString(string content)
    {
        InternedString interned = World.InternString(content);
        return new StringHandle(interned.Id, interned.Generation);
    }

    public string? Resolve(StringHandle handle)
        => new InternedString(handle.Id, handle.Generation).Resolve(World);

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
