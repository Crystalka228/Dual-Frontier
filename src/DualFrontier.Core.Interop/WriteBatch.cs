using System;
using System.Runtime.CompilerServices;
using DualFrontier.Contracts.Core;
using DualFrontier.Core.Interop.Marshalling;

namespace DualFrontier.Core.Interop;

/// <summary>
/// Command Buffer for bulk component mutations. System code records updates,
/// adds, removes; native side validates and applies atomically at Flush time.
///
/// Managed code never writes native memory directly: every mutation is a command,
/// recorded in a native batch and applied when the batch is flushed.
///
/// Usage pattern:
/// <code>
/// using var batch = world.BeginBatch&lt;NeedsComponent&gt;();
/// foreach (var (entity, needs) in batch)
/// {
///     var modified = needs;
///     modified.Satiety -= 0.002f;
///     batch.Update(entity, modified);
/// }
/// // On Dispose: the pending commands are applied together.
/// </code>
///
/// Lifecycle:
///   * Construction increments the world's active-batches counter.
///   * <see cref="Update"/>/<see cref="Add"/>/<see cref="Remove"/> append to the
///     native command buffer (one P/Invoke per call).
///   * <see cref="Flush"/> applies commands atomically. Returns count of
///     successful commands (entities still alive at flush time).
///   * <see cref="Cancel"/> discards commands without applying.
///   * <see cref="Dispose"/> releases the native handle. If the batch was
///     neither flushed nor cancelled, it flushes first.
///   * While a <see cref="SpanLease{T}"/> of the same component is held, a flush applies
///     nothing and throws, also from <see cref="Dispose"/>. Leases of other components do
///     not matter: the systems of one phase run in parallel, each on its own components.
///
/// Mutation rejection contract:
///   While ANY batch is active on the world, direct mutations via
///   <see cref="NativeWorld.AddComponent{T}"/> /
///   <see cref="NativeWorld.RemoveComponent{T}"/> /
///   <see cref="NativeWorld.DestroyEntity"/> /
///   <see cref="NativeWorld.FlushDestroyedEntities"/> /
///   <see cref="NativeWorld.AddComponents{T}"/> are rejected (no-op'd silently
///   at the C ABI boundary). Caller must Dispose all batches before resuming
///   direct mutations. Multiple concurrent batches are allowed.
/// </summary>
public sealed unsafe class WriteBatch<T> : IDisposable where T : unmanaged
{
    private readonly NativeWorld _world;
    private readonly uint _typeId;
    private IntPtr _batchHandle;
    private bool _flushed;
    private bool _cancelled;

    /// <summary>
    /// True if the batch can still record commands (not flushed, not
    /// cancelled, not disposed).
    /// </summary>
    public bool IsActive => !_flushed && !_cancelled && _batchHandle != IntPtr.Zero;

    internal WriteBatch(NativeWorld world, uint typeId, IntPtr batchHandle)
    {
        _world = world;
        _typeId = typeId;
        _batchHandle = batchHandle;
        _flushed = false;
        _cancelled = false;
    }

    /// <summary>
    /// Record a component update for an entity. Update applies only if the
    /// component is currently present on the entity (use <see cref="Add"/>
    /// to set unconditionally).
    /// </summary>
    /// <returns>True if recorded successfully; false on validation failure.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Update(EntityId entity, T value)
    {
        ThrowIfNotActive();
        T temp = value;
        int result = NativeMethods.df_batch_record_update(
            _batchHandle, EntityIdPacking.Pack(entity), &temp);
        return result != 0;
    }

    /// <summary>
    /// Record a component add for an entity. Add applies unconditionally —
    /// overwrites the existing component if present.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Add(EntityId entity, T value)
    {
        ThrowIfNotActive();
        T temp = value;
        int result = NativeMethods.df_batch_record_add(
            _batchHandle, EntityIdPacking.Pack(entity), &temp);
        return result != 0;
    }

    /// <summary>
    /// Record a component remove for an entity. Remove applies only if the
    /// component is currently present.
    /// </summary>
    public bool Remove(EntityId entity)
    {
        ThrowIfNotActive();
        int result = NativeMethods.df_batch_record_remove(
            _batchHandle, EntityIdPacking.Pack(entity));
        return result != 0;
    }

    /// <summary>
    /// Apply all recorded commands atomically. Returns count of successful
    /// commands (entities still alive at flush time, command preconditions
    /// met).
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// If the batch was already flushed or was cancelled, or if a span of
    /// <typeparamref name="T"/> is held. In that case nothing was applied and the commands are gone.
    /// </exception>
    public int Flush()
    {
        ThrowIfNotActive();
        _flushed = true;
        int result = NativeMethods.df_batch_flush(_batchHandle);
        if (result < 0)
        {
            throw new InvalidOperationException(
                $"The kernel refused a write batch of {typeof(T)}: nothing was applied. " +
                "Usually a span of the same component is still held; release it before the batch closes. " +
                "If the body of the using threw, that exception is lost behind this one.");
        }
        return result;
    }

    /// <summary>
    /// Cancel the batch — discard recorded commands without applying.
    /// Subsequent <see cref="Dispose"/> is a no-op for commands.
    /// </summary>
    public void Cancel()
    {
        if (_flushed || _cancelled || _batchHandle == IntPtr.Zero) return;
        _cancelled = true;
        NativeMethods.df_batch_cancel(_batchHandle);
    }

    /// <summary>
    /// Iterate (EntityId, T) pairs over current native storage for type T.
    /// Iteration sees a snapshot — recorded commands are NOT visible until
    /// after <see cref="Flush"/>.
    ///
    /// The yielded <see cref="EntityId"/> carries the entity's TRUE version,
    /// read through the backing lease's <see cref="SpanLease{T}.Versions"/> view
    /// (K-L22), so an id obtained here is a valid write key even when its
    /// index has been recycled. The enumerator holds a
    /// <see cref="SpanLease{T}"/> for the iteration's lifetime, so a flush
    /// is refused, and a creation that would grow the entity table throws, while a foreach
    /// over this batch is in flight.
    /// </summary>
    public BatchEnumerator GetEnumerator()
    {
        ThrowIfNotActive();
        return new BatchEnumerator(_world.AcquireSpan<T>());
    }

    /// <summary>
    /// Applies the commands unless they were flushed or cancelled, and releases the batch.
    /// A refusal here replaces an exception that is leaving the <c>using</c> body.
    /// </summary>
    /// <exception cref="InvalidOperationException">The kernel refused the commands; see <see cref="Flush"/>.</exception>
    public void Dispose()
    {
        if (_batchHandle == IntPtr.Zero) return;
        try
        {
            // The native destructor would flush too, and could not say that it was refused.
            if (IsActive) Flush();
        }
        finally
        {
            NativeMethods.df_batch_destroy(_batchHandle);
            _batchHandle = IntPtr.Zero;
            GC.SuppressFinalize(this);
        }
    }

    ~WriteBatch()
    {
        if (_batchHandle != IntPtr.Zero)
        {
            NativeMethods.df_batch_destroy(_batchHandle);
            _batchHandle = IntPtr.Zero;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ThrowIfNotActive()
    {
        if (_batchHandle == IntPtr.Zero)
            throw new ObjectDisposedException(nameof(WriteBatch<T>));
        if (_flushed)
            throw new InvalidOperationException("Batch already flushed.");
        if (_cancelled)
            throw new InvalidOperationException("Batch was cancelled.");
    }

    /// <summary>
    /// Enumerator yielding (EntityId, T) pairs over the read-time native
    /// storage snapshot. The snapshot is held alive by an internal
    /// <see cref="SpanLease{T}"/> for the duration of iteration; recorded
    /// batch commands do NOT show up until after <see cref="Flush"/>.
    /// </summary>
    public ref struct BatchEnumerator
    {
        private SpanLease<T> _lease;
        private int _index;

        internal BatchEnumerator(SpanLease<T> lease)
        {
            _lease = lease;
            _index = -1;
        }

        public bool MoveNext()
        {
            return ++_index < _lease.Count;
        }

        public (EntityId Entity, T Component) Current
        {
            get
            {
                // TRUE version, read from the world's own table (K-L22).
                // Versions is entity-index-keyed while Span/Indices are dense-keyed,
                // hence the double indirection. See SpanLease{T}.Versions.
                int entityIndex = _lease.Indices[_index];
                return (new EntityId(entityIndex, _lease.Versions[entityIndex]),
                        _lease.Span[_index]);
            }
        }

        public void Dispose()
        {
            _lease?.Dispose();
            _lease = null!;
        }
    }
}
