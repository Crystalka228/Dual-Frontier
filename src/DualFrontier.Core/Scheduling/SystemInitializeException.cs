using System;

namespace DualFrontier.Core.Scheduling;

/// <summary>
/// A system threw while the scheduler initialized a graph. It names the owner of the system, so that whoever
/// refuses the graph can say which mod is the cause. The inner exception may be of a type that the mod defined and
/// would hold its load context, so whoever catches this keeps the text and not the object.
/// </summary>
public sealed class SystemInitializeException : InvalidOperationException
{
    internal SystemInitializeException(
        string message, string systemName, string? modId, int modLoad, Exception innerException)
        : base(message, innerException)
    {
        SystemName = systemName;
        ModId = modId;
        ModLoad = modLoad;
    }

    /// <summary>The mod that owns the system; null for a core system.</summary>
    public string? ModId { get; }

    /// <summary>The load of the mod that the system belongs to; 0 for a core system.</summary>
    public int ModLoad { get; }

    /// <summary>The system, as a fault report names it.</summary>
    public string SystemName { get; }
}
