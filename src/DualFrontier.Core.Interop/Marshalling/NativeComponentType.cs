using System;
using System.Runtime.CompilerServices;

namespace DualFrontier.Core.Interop.Marshalling;

/// <summary>
/// Component id and size of <typeparamref name="T"/> for a
/// <see cref="NativeWorld"/> without a registry: the id is the FNV-1a hash of the
/// assembly-qualified name, and two names may collide. A world with a
/// <see cref="ComponentTypeRegistry"/> issues its ids there (К-L4).
/// </summary>
[Obsolete("Use ComponentTypeRegistry for explicit deterministic ids. " +
          "FNV-1a hash collision-prone — see K-L4 rationale.", error: false)]
internal static class NativeComponentType<T> where T : unmanaged
{
    internal static readonly uint TypeId = ComputeTypeId(typeof(T));

    internal static readonly int Size = Unsafe.SizeOf<T>();

    private static uint ComputeTypeId(Type type)
    {
        string name = type.AssemblyQualifiedName ?? type.FullName ?? type.Name;
        // FNV-1a 32-bit — deterministic and allocation-free after the string.
        const uint offsetBasis = 2166136261u;
        const uint prime = 16777619u;
        uint hash = offsetBasis;
        foreach (char c in name)
        {
            hash ^= c;
            hash *= prime;
        }
        return hash;
    }
}
