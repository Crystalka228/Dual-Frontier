using System;
using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Sdk;
using DualFrontier.Core.Interop.Marshalling;

namespace DualFrontier.Core.Interop;

/// <summary>
/// Managed owner of one native <c>World</c>: entities, unmanaged components,
/// fields, interned strings and the component-owned collections. It is the only
/// production component storage (К-L11); managed class components are kept by
/// the mod that declares them (К-L3.1).
///
/// The native component stores carry no lock: one writer per component type at a
/// time, which the <c>[SystemAccess]</c> graph arranges
/// (CONCURRENCY_AND_MEMORY_MODEL section 3.1, world storage). Strings, and the
/// creation and lookup of maps, sets and composites, may come from several threads
/// at once; the elements of one collection may not.
/// </summary>
public sealed class NativeWorld : IDisposable
{
    private IntPtr _handle;
    private readonly ComponentTypeRegistry? _registry;

    // Ids of component-owned maps, sets and composites. The native world creates
    // the object on the first use of a non-zero id, so counting here is enough;
    // 0 means none.
    private int _nextMapId;
    private int _nextSetId;
    private int _nextCompositeId;

    /// <summary>
    /// The native handle, for the leases and bridges of this assembly.
    /// </summary>
    internal IntPtr HandleForInternalUse => _handle;

    /// <summary>
    /// The same handle, named for the test assemblies that reach it.
    /// </summary>
    internal IntPtr HandleForInternalUseTest => _handle;

    /// <summary>
    /// The component type registry of this world, or null when ids are name hashes.
    /// </summary>
    public ComponentTypeRegistry? Registry => _registry;

    /// <summary>
    /// A world without a registry: a component id is the FNV-1a hash of the type's
    /// assembly-qualified name, and two names may collide. Production passes a
    /// registry (К-L4).
    /// </summary>
    public NativeWorld() : this(null) { }

    /// <summary>
    /// Creates a world.
    /// </summary>
    /// <param name="registry">
    /// Issues the component ids (К-L4), or null to hash type names instead.
    /// </param>
    public NativeWorld(ComponentTypeRegistry? registry)
    {
        _handle = NativeMethods.df_world_create();
        if (_handle == IntPtr.Zero)
        {
            throw new InvalidOperationException(
                "df_world_create returned null — native library failed to allocate a World.");
        }
        _registry = registry;
        Fields = new FieldRegistry(_handle);
    }

    /// <summary>
    /// Wraps a world that <c>df_engine_bootstrap</c> created (К-L5); the instance
    /// owns it from here.
    /// </summary>
    internal static NativeWorld AdoptBootstrappedHandle(IntPtr handle,
                                                       ComponentTypeRegistry? registry)
    {
        if (handle == IntPtr.Zero)
        {
            throw new ArgumentException("Cannot adopt null handle", nameof(handle));
        }
        return new NativeWorld(handle, registry);
    }

    private NativeWorld(IntPtr existingHandle, ComponentTypeRegistry? registry)
    {
        _handle = existingHandle;
        _registry = registry;
        Fields = new FieldRegistry(_handle);
    }

    /// <summary>
    /// Field storage of this world. A cell is named by field, x and y, not by an
    /// entity.
    /// </summary>
    public FieldRegistry Fields { get; }

    /// <summary>
    /// Mints a live entity.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The native world refused: the entity table had to grow while a versions
    /// view was held (each <see cref="SpanLease{T}"/> holds one), which would have
    /// moved the table under the view.
    /// </exception>
    /// <remarks>
    /// The ABI reports the refusal as zero, which unpacks to
    /// <see cref="EntityId.Invalid"/>. It is thrown here because every component
    /// added to that id would be dropped without a word.
    /// </remarks>
    public EntityId CreateEntity()
    {
        ThrowIfDisposed();
        ulong packed = NativeMethods.df_world_create_entity(_handle);
        EntityId id = EntityIdPacking.Unpack(packed);

        if (!id.IsValid)
        {
            throw new InvalidOperationException(
                "CreateEntity was refused by the native world. The entity table needed to " +
                "grow while a versions view was held — dispose any outstanding SpanLease " +
                "(each holds a versions view) before minting entities.");
        }

        return id;
    }

    public void DestroyEntity(EntityId id)
    {
        ThrowIfDisposed();
        NativeMethods.df_world_destroy_entity(_handle, EntityIdPacking.Pack(id));
    }

    public bool IsAlive(EntityId id)
    {
        ThrowIfDisposed();
        return NativeMethods.df_world_is_alive(_handle, EntityIdPacking.Pack(id)) != 0;
    }

    public int EntityCount
    {
        get
        {
            ThrowIfDisposed();
            return NativeMethods.df_world_entity_count(_handle);
        }
    }

    public void FlushDestroyedEntities()
    {
        ThrowIfDisposed();
        NativeMethods.df_world_flush_destroyed(_handle);
    }

    public unsafe void AddComponent<T>(EntityId id, T value) where T : unmanaged
    {
        ThrowIfDisposed();
        uint typeId = ResolveTypeId<T>();
        NativeMethods.df_world_add_component(
            _handle,
            EntityIdPacking.Pack(id),
            typeId,
            &value,
            ResolveTypeSize<T>());
    }

    public unsafe bool TryGetComponent<T>(EntityId id, out T value) where T : unmanaged
    {
        ThrowIfDisposed();
        T tmp = default;
        int ok = NativeMethods.df_world_get_component(
            _handle,
            EntityIdPacking.Pack(id),
            ResolveTypeId<T>(),
            &tmp,
            ResolveTypeSize<T>());
        value = tmp;
        return ok != 0;
    }

    public T GetComponent<T>(EntityId id) where T : unmanaged
    {
        if (!TryGetComponent(id, out T value))
        {
            throw new InvalidOperationException(
                $"Component {typeof(T).Name} not found for entity {id}.");
        }
        return value;
    }

    public bool HasComponent<T>(EntityId id) where T : unmanaged
    {
        ThrowIfDisposed();
        return NativeMethods.df_world_has_component(
            _handle,
            EntityIdPacking.Pack(id),
            ResolveTypeId<T>()) != 0;
    }

    public void RemoveComponent<T>(EntityId id) where T : unmanaged
    {
        ThrowIfDisposed();
        NativeMethods.df_world_remove_component(
            _handle,
            EntityIdPacking.Pack(id),
            ResolveTypeId<T>());
    }

    public int GetComponentCount<T>() where T : unmanaged
    {
        ThrowIfDisposed();
        return NativeMethods.df_world_component_count(
            _handle,
            ResolveTypeId<T>());
    }

    /// <summary>
    /// Adds one component per entity in one native call.
    /// </summary>
    /// <typeparam name="T">Unmanaged component type.</typeparam>
    /// <param name="entities">The entities. Length must match <paramref name="components"/>.</param>
    /// <param name="components">The values, in the order of <paramref name="entities"/>.</param>
    /// <exception cref="ArgumentException">The spans have different lengths.</exception>
    public unsafe void AddComponents<T>(ReadOnlySpan<EntityId> entities,
                                        ReadOnlySpan<T> components) where T : unmanaged
    {
        ThrowIfDisposed();
        if (entities.Length != components.Length)
        {
            throw new ArgumentException(
                $"Mismatched lengths: {entities.Length} entities, {components.Length} components");
        }
        if (entities.Length == 0) return;

        uint typeId = ResolveTypeId<T>();
        int size = ResolveTypeSize<T>();

        // The ABI takes packed ids: on the stack for a small batch, pooled above
        // that, so a per-tick caller allocates nothing.
        ulong[]? rentedBuffer = null;
        try
        {
            scoped Span<ulong> packed;
            if (entities.Length <= 256)
            {
                packed = stackalloc ulong[entities.Length];
            }
            else
            {
                rentedBuffer = ArrayPool<ulong>.Shared.Rent(entities.Length);
                packed = rentedBuffer.AsSpan(0, entities.Length);
            }
            for (int i = 0; i < entities.Length; i++)
            {
                packed[i] = EntityIdPacking.Pack(entities[i]);
            }

            fixed (ulong* entitiesPtr = packed)
            fixed (T* componentsPtr = components)
            {
                NativeMethods.df_world_add_components_bulk(
                    _handle, entitiesPtr, typeId, componentsPtr, size, entities.Length);
            }
        }
        finally
        {
            if (rentedBuffer != null)
            {
                ArrayPool<ulong>.Shared.Return(rentedBuffer);
            }
        }
    }

    /// <summary>
    /// Reads one component per entity in one native call and returns how many were
    /// found. The slot of an absent entity or component is zeroed.
    /// </summary>
    public unsafe int GetComponents<T>(ReadOnlySpan<EntityId> entities,
                                       Span<T> output) where T : unmanaged
    {
        ThrowIfDisposed();
        if (entities.Length != output.Length)
        {
            throw new ArgumentException(
                $"Mismatched lengths: {entities.Length} entities, {output.Length} output");
        }
        if (entities.Length == 0) return 0;

        uint typeId = ResolveTypeId<T>();
        int size = ResolveTypeSize<T>();

        // Packed as in AddComponents.
        ulong[]? rentedBuffer = null;
        try
        {
            scoped Span<ulong> packed;
            if (entities.Length <= 256)
            {
                packed = stackalloc ulong[entities.Length];
            }
            else
            {
                rentedBuffer = ArrayPool<ulong>.Shared.Rent(entities.Length);
                packed = rentedBuffer.AsSpan(0, entities.Length);
            }
            for (int i = 0; i < entities.Length; i++)
            {
                packed[i] = EntityIdPacking.Pack(entities[i]);
            }

            fixed (ulong* entitiesPtr = packed)
            fixed (T* outputPtr = output)
            {
                return NativeMethods.df_world_get_components_bulk(
                    _handle, entitiesPtr, typeId, outputPtr, size, entities.Length);
            }
        }
        finally
        {
            if (rentedBuffer != null)
            {
                ArrayPool<ulong>.Shared.Return(rentedBuffer);
            }
        }
    }

    /// <summary>
    /// A read lease over the dense storage of <typeparamref name="T"/>, with the
    /// entity indices and the version table (К-L7, К-L22).
    ///
    /// While any lease or batch is outstanding the native world refuses to add,
    /// remove, destroy or flush, and the refusal is silent on this side. A lease
    /// also holds the entity table in place, so <see cref="CreateEntity"/> may
    /// throw. Dispose it before mutating.
    /// </summary>
    public unsafe SpanLease<T> AcquireSpan<T>() where T : unmanaged
    {
        ThrowIfDisposed();

        uint typeId = ResolveTypeId<T>();
        void* densePtr;
        int* indicesPtr;
        int count;

        int result = NativeMethods.df_world_acquire_span(
            _handle, typeId, &densePtr, &indicesPtr, &count);

        if (result == 0)
        {
            throw new InvalidOperationException(
                $"Failed to acquire span for component type {typeof(T).Name}");
        }

        // The versions view comes after the component span, so that the lease
        // hands out true generations (К-L22). A failure here must not leak the
        // span: the world would refuse mutation for good.
        int* versionsPtr;
        int versionsCount;
        int versionsResult = NativeMethods.df_world_acquire_versions(
            _handle, &versionsPtr, &versionsCount);

        if (versionsResult == 0)
        {
            NativeMethods.df_world_release_span(_handle, typeId);
            throw new InvalidOperationException(
                $"Failed to acquire the versions view for component type {typeof(T).Name}");
        }

        return new SpanLease<T>(this, typeId, densePtr, indicesPtr, count,
                                versionsPtr, versionsCount);
    }

    /// <summary>
    /// Records add, remove and update commands for <typeparamref name="T"/> and
    /// applies them at <see cref="WriteBatch{T}.Flush"/>, or at Dispose (К-L7).
    /// While a batch is open the native world refuses direct mutations, silently
    /// on this side. Several batches may be open.
    /// </summary>
    public WriteBatch<T> BeginBatch<T>() where T : unmanaged
    {
        ThrowIfDisposed();

        uint typeId = ResolveTypeId<T>();
        int size = ResolveTypeSize<T>();

        IntPtr batchHandle = NativeMethods.df_world_begin_batch(_handle, typeId, size);
        if (batchHandle == IntPtr.Zero)
        {
            throw new InvalidOperationException(
                $"Failed to begin batch for component type {typeof(T).Name}");
        }

        return new WriteBatch<T>(this, typeId, batchHandle);
    }

    /// <summary>
    /// Hands the native world the Vulkan handles its compute pipelines need.
    /// Returns false when the native side refuses.
    /// </summary>
    public bool AttachVulkan(
        IntPtr vkInstance,
        IntPtr vkPhysicalDevice,
        IntPtr vkDevice,
        IntPtr vkAsyncComputeQueue,
        uint asyncComputeQueueFamilyIndex)
    {
        if (_handle == IntPtr.Zero)
        {
            throw new ObjectDisposedException(nameof(NativeWorld));
        }
        return NativeMethods.df_world_attach_vulkan(
            _handle, vkInstance, vkPhysicalDevice, vkDevice,
            vkAsyncComputeQueue, asyncComputeQueueFamilyIndex) == 1;
    }

    /// <summary>
    /// Registers a compute pipeline and returns its id; 0 when Vulkan is not
    /// attached, the name is taken or the SPIR-V is empty or misaligned.
    /// </summary>
    public unsafe uint RegisterComputePipeline(
        string pipelineName,
        ReadOnlySpan<byte> spirvBytecode,
        uint descriptorBindingCount,
        uint pushConstantSize = 0)
    {
        if (_handle == IntPtr.Zero)
        {
            throw new ObjectDisposedException(nameof(NativeWorld));
        }
        ArgumentNullException.ThrowIfNull(pipelineName);

        Span<byte> nameUtf8 = stackalloc byte[System.Text.Encoding.UTF8.GetByteCount(pipelineName) + 1];
        int written = System.Text.Encoding.UTF8.GetBytes(pipelineName, nameUtf8);
        nameUtf8[written] = 0;

        fixed (byte* namePtr = nameUtf8)
        fixed (byte* codePtr = spirvBytecode)
        {
            return NativeMethods.df_world_register_compute_pipeline(
                _handle, namePtr, codePtr, spirvBytecode.Length,
                descriptorBindingCount, pushConstantSize);
        }
    }

    /// <summary>
    /// Dispatches a registered pipeline over a field, with the push constants.
    /// </summary>
    public unsafe bool DispatchFieldCompute(
        string fieldName,
        uint pipelineId,
        ReadOnlySpan<byte> pushConstantData,
        uint dispatchX,
        uint dispatchY,
        uint dispatchZ)
    {
        if (_handle == IntPtr.Zero)
        {
            throw new ObjectDisposedException(nameof(NativeWorld));
        }
        ArgumentNullException.ThrowIfNull(fieldName);

        Span<byte> nameUtf8 = stackalloc byte[System.Text.Encoding.UTF8.GetByteCount(fieldName) + 1];
        int written = System.Text.Encoding.UTF8.GetBytes(fieldName, nameUtf8);
        nameUtf8[written] = 0;

        fixed (byte* namePtr = nameUtf8)
        fixed (byte* pcPtr = pushConstantData)
        {
            return NativeMethods.df_world_field_dispatch_compute(
                _handle, namePtr, pipelineId,
                pushConstantData.IsEmpty ? null : pcPtr, pushConstantData.Length,
                dispatchX, dispatchY, dispatchZ) == 1;
        }
    }

    public int ComputePipelineCount()
    {
        if (_handle == IntPtr.Zero)
        {
            throw new ObjectDisposedException(nameof(NativeWorld));
        }
        return NativeMethods.df_world_compute_pipeline_count(_handle);
    }

    // The df_status values that df_world_active_span_count and
    // df_world_destroy_checked return (df_capi.h).
    private const int DfStatusOk = 0;
    private const int DfStatusWorldBusy = 6;

    /// <summary>
    /// The number of outstanding component spans.
    /// </summary>
    public int ActiveSpanCount()
    {
        ThrowIfDisposed();
        int status = NativeMethods.df_world_active_span_count(_handle, out int count);
        if (status != DfStatusOk)
        {
            throw new InvalidOperationException(
                $"df_world_active_span_count returned df_status {status}");
        }
        return count;
    }

    /// <summary>
    /// The checked teardown: destroys the world only when no component span and no
    /// write batch is outstanding. Otherwise it refuses at once, leaving the world
    /// intact, and reports the counts; it does not wait. The session shutdown
    /// calls it after its fence and fails fast on a refusal, with no retry and no
    /// forced destroy (К-L20; RESOURCE_OWNERSHIP_AND_LIFETIME section 6.2). A call
    /// on a destroyed world reports it destroyed.
    /// </summary>
    public WorldTeardownResult DisposeChecked()
    {
        if (_handle == IntPtr.Zero)
        {
            return new WorldTeardownResult(Destroyed: true, ActiveSpans: 0, ActiveBatches: 0);
        }

        int status = NativeMethods.df_world_destroy_checked(
            _handle, out int spans, out int batches);
        if (status == DfStatusWorldBusy)
        {
            // Refused: the world keeps its handle.
            return new WorldTeardownResult(Destroyed: false, ActiveSpans: spans, ActiveBatches: batches);
        }

        // Destroyed, or a status that says the handle is unusable: retire it
        // either way.
        _handle = IntPtr.Zero;
        GC.SuppressFinalize(this);
        return new WorldTeardownResult(Destroyed: status == DfStatusOk, ActiveSpans: spans, ActiveBatches: batches);
    }

    /// <summary>
    /// The unchecked teardown: destroys the world whatever is still borrowed, and
    /// a live span or batch then points into freed memory
    /// (RESOURCE_OWNERSHIP_AND_LIFETIME section 6.1). For callers that own the
    /// world alone; the session shutdown uses <see cref="DisposeChecked"/>.
    /// </summary>
    public void Dispose()
    {
        if (_handle != IntPtr.Zero)
        {
            NativeMethods.df_world_destroy(_handle);
            _handle = IntPtr.Zero;
        }
        GC.SuppressFinalize(this);
    }

    // A backstop against a leak, not a teardown path: it destroys unchecked,
    // because a finalizer cannot act on a refusal.
    ~NativeWorld()
    {
        if (_handle != IntPtr.Zero)
        {
            NativeMethods.df_world_destroy(_handle);
            _handle = IntPtr.Zero;
        }
    }

    private void ThrowIfDisposed()
    {
        if (_handle == IntPtr.Zero)
        {
            throw new ObjectDisposedException(nameof(NativeWorld));
        }
    }

    /// <summary>
    /// The component id of <typeparamref name="T"/>. A world with a registry
    /// registers an unseen type on first use, under the kernel owner, only when the
    /// type comes from the default load context (К-L4). Any other type throws: this
    /// assembly knows no mods, and filing a mod's component under the kernel would
    /// merge identities across owners; the mod pipeline registers it at load. The
    /// test is the default context, not collectibility, because the shared-mod
    /// context is not collectible and holds mod types. Without a registry the id is
    /// the name hash.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private uint ResolveTypeId<T>() where T : unmanaged
    {
        if (_registry != null)
        {
            // Whoever owns the type, a bound id answers.
            if (_registry.TryGetCachedId(typeof(T), out uint bound))
            {
                return bound;
            }

            AssemblyLoadContext? context = AssemblyLoadContext.GetLoadContext(typeof(T).Assembly);
            if (!ReferenceEquals(context, AssemblyLoadContext.Default))
            {
                throw new InvalidOperationException(
                    $"Component type {typeof(T).FullName} comes from the '{context?.Name ?? "<none>"}' " +
                    "load context and has no registered component identity. Implicit registration is " +
                    "available to kernel surface only. A mod must declare its components explicitly: " +
                    "call IModApi.RegisterComponent<T>() from the mod's Initialize, and the pipeline " +
                    "allocates the id under the mod's own owner namespace at load.");
            }

            // Idempotent: a second call returns the same id.
            return _registry.Register<T>();
        }
#pragma warning disable CS0618 // NativeComponentType<T> is the path of a world without a registry.
        uint typeId = NativeComponentType<T>.TypeId;
        return typeId;
#pragma warning restore CS0618
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int ResolveTypeSize<T>() where T : unmanaged
    {
        return Unsafe.SizeOf<T>();
    }

    // ---- Reference primitives ----------------------------------------------

    /// <summary>
    /// Interns <paramref name="content"/> in this world's string pool and returns
    /// its id with the generation. Empty input gives the empty value.
    /// </summary>
    public unsafe InternedString InternString(string content)
    {
        ThrowIfDisposed();
        if (content is null) throw new ArgumentNullException(nameof(content));
        if (content.Length == 0)
        {
            return new InternedString(0, 0);
        }

        int byteCount = System.Text.Encoding.UTF8.GetByteCount(content);
        Span<byte> buffer = byteCount <= 256
            ? stackalloc byte[byteCount]
            : new byte[byteCount];
        System.Text.Encoding.UTF8.GetBytes(content, buffer);

        uint id;
        fixed (byte* ptr = buffer)
        {
            id = NativeMethods.df_world_intern_string(_handle, ptr, byteCount);
        }
        if (id == 0)
        {
            return new InternedString(0, 0);
        }
        uint generation = NativeMethods.df_world_string_generation(_handle, id);
        return new InternedString(id, generation);
    }

    /// <summary>
    /// The content, or null for the empty value and for an id the pool does not
    /// hold at that generation. A value means something only in the world that
    /// issued it.
    /// </summary>
    public unsafe string? ResolveInternedString(InternedString interned)
    {
        ThrowIfDisposed();
        if (interned.IsEmpty) return null;

        // The native side copies at most the buffer's length, so a full buffer may
        // hold a truncated string: grow and ask again.
        const int InitialCapacity = 256;
        byte[]? rented = null;
        Span<byte> buffer = stackalloc byte[InitialCapacity];

        int written;
        while (true)
        {
            fixed (byte* ptr = buffer)
            {
                written = NativeMethods.df_world_resolve_string(
                    _handle, interned.Id, interned.Generation,
                    ptr, buffer.Length);
            }
            if (written == 0)
            {
                if (rented is not null) System.Buffers.ArrayPool<byte>.Shared.Return(rented);
                return null;
            }
            if (written < buffer.Length)
            {
                break;
            }
            if (rented is not null)
            {
                System.Buffers.ArrayPool<byte>.Shared.Return(rented);
            }
            rented = System.Buffers.ArrayPool<byte>.Shared.Rent(buffer.Length * 2);
            buffer = rented;
        }

        string result = System.Text.Encoding.UTF8.GetString(buffer.Slice(0, written));
        if (rented is not null) System.Buffers.ArrayPool<byte>.Shared.Return(rented);
        return result;
    }

    /// <summary>
    /// A wrapper over the keyed map with this id, which the native world creates on
    /// first use.
    /// </summary>
    public NativeMap<TKey, TValue> GetKeyedMap<TKey, TValue>(uint mapId)
        where TKey : unmanaged
        where TValue : unmanaged
    {
        ThrowIfDisposed();
        if (mapId == 0) throw new ArgumentOutOfRangeException(nameof(mapId), "Map id 0 reserved as empty sentinel.");

        IntPtr handle = NativeMethods.df_world_get_keyed_map(
            _handle, mapId,
            Unsafe.SizeOf<TKey>(), Unsafe.SizeOf<TValue>());
        if (handle == IntPtr.Zero)
        {
            throw new InvalidOperationException(
                $"df_world_get_keyed_map returned null for map_id={mapId}, " +
                $"key_size={Unsafe.SizeOf<TKey>()}, value_size={Unsafe.SizeOf<TValue>()}.");
        }
        return new NativeMap<TKey, TValue>(mapId, handle);
    }

    public NativeComposite<T> GetComposite<T>(uint compositeId) where T : unmanaged
    {
        ThrowIfDisposed();
        if (compositeId == 0) throw new ArgumentOutOfRangeException(nameof(compositeId), "Composite id 0 reserved as empty sentinel.");

        IntPtr handle = NativeMethods.df_world_get_composite(
            _handle, compositeId, Unsafe.SizeOf<T>());
        if (handle == IntPtr.Zero)
        {
            throw new InvalidOperationException(
                $"df_world_get_composite returned null for composite_id={compositeId}, " +
                $"element_size={Unsafe.SizeOf<T>()}.");
        }
        return new NativeComposite<T>(compositeId, handle);
    }

    public NativeSet<T> GetSet<T>(uint setId) where T : unmanaged
    {
        ThrowIfDisposed();
        if (setId == 0) throw new ArgumentOutOfRangeException(nameof(setId), "Set id 0 reserved as empty sentinel.");

        IntPtr handle = NativeMethods.df_world_get_set(
            _handle, setId, Unsafe.SizeOf<T>());
        if (handle == IntPtr.Zero)
        {
            throw new InvalidOperationException(
                $"df_world_get_set returned null for set_id={setId}, element_size={Unsafe.SizeOf<T>()}.");
        }
        return new NativeSet<T>(setId, handle);
    }

    /// <summary>
    /// A new map id of this world, counted from 1; 0 means no map.
    /// </summary>
    public uint AllocateMapId()
    {
        ThrowIfDisposed();
        return (uint)System.Threading.Interlocked.Increment(ref _nextMapId);
    }

    /// <summary>
    /// A new set id, counted as <see cref="AllocateMapId"/> counts.
    /// </summary>
    public uint AllocateSetId()
    {
        ThrowIfDisposed();
        return (uint)System.Threading.Interlocked.Increment(ref _nextSetId);
    }

    /// <summary>
    /// A new composite id, counted as <see cref="AllocateMapId"/> counts.
    /// </summary>
    public uint AllocateCompositeId()
    {
        ThrowIfDisposed();
        return (uint)System.Threading.Interlocked.Increment(ref _nextCompositeId);
    }

    /// <summary>
    /// A new map with its own storage.
    /// </summary>
    public NativeMap<TKey, TValue> CreateMap<TKey, TValue>()
        where TKey : unmanaged
        where TValue : unmanaged
    {
        return GetKeyedMap<TKey, TValue>(AllocateMapId());
    }

    /// <summary>
    /// A new set with its own storage.
    /// </summary>
    public NativeSet<T> CreateSet<T>() where T : unmanaged
    {
        return GetSet<T>(AllocateSetId());
    }

    /// <summary>
    /// <see cref="InternString"/>, returning the Contracts handle: what a component
    /// field holds when a mod must read it, since no Core.Interop type crosses the
    /// SDK surface.
    /// </summary>
    public StringHandle InternHandle(string content)
    {
        InternedString interned = InternString(content);
        return new StringHandle(interned.Id, interned.Generation);
    }

    /// <summary>
    /// The content of the handle, or null for the empty value and a stale
    /// generation. The caller decides what an absent string shows.
    /// </summary>
    public string? Resolve(StringHandle handle)
        => ResolveInternedString(new InternedString(handle.Id, handle.Generation));

    /// <summary>
    /// A new composite as the Contracts handle that a component stores. The handle
    /// holds no pointer; <see cref="GetComposite{T}(uint)"/> binds a wrapper from
    /// its id.
    /// </summary>
    public CompositeHandle<T> CreateCompositeHandle<T>() where T : unmanaged
        => new(AllocateCompositeId());

    /// <summary>
    /// A new composite, as the wrapper.
    /// </summary>
    public NativeComposite<T> CreateComposite<T>() where T : unmanaged
    {
        return GetComposite<T>(AllocateCompositeId());
    }

    public unsafe void BeginModScope(string modId)
    {
        ThrowIfDisposed();
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        WithUtf8(modId, ptr => NativeMethods.df_world_begin_mod_scope(_handle, ptr));
    }

    public unsafe void EndModScope(string modId)
    {
        ThrowIfDisposed();
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        WithUtf8(modId, ptr => NativeMethods.df_world_end_mod_scope(_handle, ptr));
    }

    /// <summary>
    /// Releases the strings that only this scope owns. Not while a system runs:
    /// <see cref="InternString"/> asks for the id and for its generation in two
    /// calls, and a release between them could pair the id with a later string.
    /// </summary>
    public unsafe void ClearModScope(string modId)
    {
        ThrowIfDisposed();
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        WithUtf8(modId, ptr => NativeMethods.df_world_clear_mod_scope(_handle, ptr));
    }

    /// <summary>Number of currently-allocated string ids in the pool.</summary>
    public int StringPoolCount => NativeMethods.df_world_string_pool_count(_handle);

    /// <summary>Current pool generation tag — bumps on each id reclaim.</summary>
    public uint StringPoolCurrentGeneration =>
        NativeMethods.df_world_string_pool_current_generation(_handle);

    private unsafe delegate void Utf8Action(byte* ptr);

    private unsafe void WithUtf8(string text, Utf8Action action)
    {
        // C ABI expects a null-terminated UTF-8 string. The encoded payload
        // is small (mod ids are short identifiers); stackalloc is the right
        // shape here.
        int byteCount = System.Text.Encoding.UTF8.GetByteCount(text);
        Span<byte> buffer = byteCount + 1 <= 256
            ? stackalloc byte[byteCount + 1]
            : new byte[byteCount + 1];
        System.Text.Encoding.UTF8.GetBytes(text, buffer.Slice(0, byteCount));
        buffer[byteCount] = 0;
        fixed (byte* ptr = buffer)
        {
            action(ptr);
        }
    }
}
