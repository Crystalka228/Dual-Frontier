using System;

namespace DualFrontier.Contracts.Modding;

/// <summary>
/// Thrown when a mod does what it has not declared: an event or a field without the capability in its
/// manifest, or a component that the <c>[SystemAccess]</c> of its system does not name.
/// </summary>
public sealed class CapabilityViolationException : Exception
{
    /// <summary>Creates an instance with no message.</summary>
    public CapabilityViolationException()
    {
    }

    /// <summary>Creates an instance with the given message.</summary>
    public CapabilityViolationException(string message)
        : base(message)
    {
    }

    /// <summary>Creates an instance with the given message and inner exception.</summary>
    public CapabilityViolationException(string message, Exception inner)
        : base(message, inner)
    {
    }
}
