using System;

namespace DualFrontier.Contracts.Attributes;

/// <summary>
/// The components a system reads and those it writes. The scheduler puts systems that do not meet here side
/// by side on different threads (THREADING section 4, <c>[SystemAccess]</c> declarations), so a component that is touched and not declared is a
/// race. A system of a mod is refused such an access (MOD_OS_ARCHITECTURE section 10.1, the mechanisms).
/// Events are not declared here. The attribute is not inherited: each system declares for itself.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class SystemAccessAttribute : Attribute
{
    /// <summary>The components the system reads.</summary>
    public Type[] Reads { get; }

    /// <summary>The components the system changes; it may read them too.</summary>
    public Type[] Writes { get; }

    /// <param name="reads">What the system reads.</param>
    /// <param name="writes">What it changes.</param>
    public SystemAccessAttribute(Type[] reads, Type[] writes)
    {
        Reads = reads ?? Array.Empty<Type>();
        Writes = writes ?? Array.Empty<Type>();
    }
}
