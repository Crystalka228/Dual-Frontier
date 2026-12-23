using System;
using System.Collections.Generic;
using DualFrontier.Contracts.Modding;

namespace DualFrontier.Core.Interop;

/// <summary>
/// The fields of one <see cref="NativeWorld"/> as managed code sees them: the handle of each, its element
/// type, and who registered it. The native side owns the storage (FIELDS section 7, managed bridge).
/// </summary>
/// <remarks>
/// A second registration by the same owner with the same type and size returns the first handle. Another
/// owner, type or size throws. The lock guards the table only; K-L7 keeps the world itself on one thread.
/// </remarks>
public sealed class FieldRegistry
{
    private readonly IntPtr _worldHandle;
    private readonly Dictionary<string, Entry> _fields = new();
    private readonly object _lock = new();

    internal FieldRegistry(IntPtr worldHandle)
    {
        _worldHandle = worldHandle;
    }

    /// <summary>Registers a field that belongs to nobody.</summary>
    public FieldHandle<T> Register<T>(string id, int width, int height) where T : unmanaged
        => Register<T>(owner: null, id, width, height);

    /// <summary>
    /// Registers a field of <paramref name="owner"/>, which is <c>mod.&lt;modId&gt;</c> for a mod
    /// (MOD_OS_ARCHITECTURE section 3.3, reserved namespaces). The owner is kept because the id does not
    /// give it away: a mod id has dots itself and can be the beginning of another one.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The id is registered by another owner, or with another type or size.
    /// </exception>
    public unsafe FieldHandle<T> Register<T>(string? owner, string id, int width, int height) where T : unmanaged
    {
        if (string.IsNullOrEmpty(id))
            throw new ArgumentException("Field id must be non-empty", nameof(id));
        if (width <= 0 || height <= 0)
            throw new ArgumentException("Field dimensions must be positive");

        lock (_lock)
        {
            if (_fields.TryGetValue(id, out Entry existing))
            {
                if (!string.Equals(existing.Owner, owner, StringComparison.Ordinal))
                    throw new InvalidOperationException(
                        $"Field '{id}' is already registered by {existing.Owner ?? "the host"}");
                if (existing.Handle is FieldHandle<T> typed
                    && typed.Width == width && typed.Height == height)
                {
                    return typed;
                }
                throw new InvalidOperationException(
                    $"Field '{id}' already registered with different type or dimensions");
            }

            int cellSize = sizeof(T);
            int result;
            int byteCount = System.Text.Encoding.UTF8.GetByteCount(id);
            Span<byte> buffer = byteCount + 1 <= 256
                ? stackalloc byte[byteCount + 1]
                : new byte[byteCount + 1];
            System.Text.Encoding.UTF8.GetBytes(id, buffer.Slice(0, byteCount));
            buffer[byteCount] = 0;
            fixed (byte* idPtr = buffer)
            {
                result = NativeMethods.df_world_register_field(_worldHandle, idPtr, width, height, cellSize);
            }
            if (result != 1)
                throw new InvalidOperationException($"Native registration failed for field '{id}'");

            var handle = new FieldHandle<T>(_worldHandle, id, width, height);
            _fields[id] = new Entry(handle, owner);
            return handle;
        }
    }

    public FieldHandle<T> Get<T>(string id) where T : unmanaged
    {
        lock (_lock)
        {
            if (!_fields.TryGetValue(id, out Entry existing))
                throw new InvalidOperationException($"Field '{id}' is not registered");
            if (existing.Handle is not FieldHandle<T> typed)
                throw new InvalidOperationException(
                    $"Field '{id}' is registered with element type {existing.Handle.ElementType.Name}, not {typeof(T).Name}");
            return typed;
        }
    }

    public bool TryGet<T>(string id, out FieldHandle<T>? handle) where T : unmanaged
    {
        lock (_lock)
        {
            handle = null;
            if (!_fields.TryGetValue(id, out Entry existing)) return false;
            if (existing.Handle is not FieldHandle<T> typed) return false;
            handle = typed;
            return true;
        }
    }

    public bool IsRegistered(string id)
    {
        lock (_lock) return _fields.ContainsKey(id);
    }

    /// <summary>
    /// Says who registered the field: the owner, or null for a field that belongs to nobody. False when
    /// there is no such field.
    /// </summary>
    public bool TryGetOwner(string id, out string? owner)
    {
        lock (_lock)
        {
            bool found = _fields.TryGetValue(id, out Entry entry);
            owner = entry.Owner;
            return found;
        }
    }

    public unsafe void Unregister(string id)
    {
        lock (_lock)
        {
            if (!_fields.Remove(id)) return;
            int byteCount = System.Text.Encoding.UTF8.GetByteCount(id);
            Span<byte> buffer = byteCount + 1 <= 256
                ? stackalloc byte[byteCount + 1]
                : new byte[byteCount + 1];
            System.Text.Encoding.UTF8.GetBytes(id, buffer.Slice(0, byteCount));
            buffer[byteCount] = 0;
            fixed (byte* idPtr = buffer)
            {
                NativeMethods.df_world_field_unregister(_worldHandle, idPtr);
            }
        }
    }

    public int Count
    {
        get { lock (_lock) return _fields.Count; }
    }

    private readonly record struct Entry(IFieldHandle Handle, string? Owner);
}
