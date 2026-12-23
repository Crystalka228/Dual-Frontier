using System;
using System.Collections.Generic;

namespace DualFrontier.Core.Scheduling;

/// <summary>
/// The mods whose systems the scheduler skips because they faulted
/// (ENGINE_LIFECYCLE_AND_TRANSACTIONS section 2.3, mod fault handling). A mod enters on its first
/// fault and leaves when it is unloaded, so that the same id can run again. Skipping is all that
/// can be done inside a tick: the graph cannot be rebuilt while its phases run.
///
/// <para>
/// Any thread may call any member. <see cref="IsQuarantined"/> runs before every mod system on
/// every tick and takes no lock.
/// </para>
/// </summary>
internal sealed class ModQuarantine
{
    private readonly object _writeLock = new();

    // Never changed after it is assigned: a writer puts a new set in its place. That is what lets
    // the parallel phase read it without a lock.
    private volatile HashSet<string> _quarantined = new(StringComparer.Ordinal);

    /// <summary>Adds a mod. Returns true for the call that added it, so one caller can report it.</summary>
    internal bool Quarantine(string modId)
    {
        lock (_writeLock)
        {
            if (_quarantined.Contains(modId))
                return false;
            _quarantined = new HashSet<string>(_quarantined, StringComparer.Ordinal) { modId };
            return true;
        }
    }

    /// <summary>Takes a mod out. An id that is not in the set is not an error.</summary>
    internal void Release(string modId)
    {
        lock (_writeLock)
        {
            if (!_quarantined.Contains(modId))
                return;
            var remaining = new HashSet<string>(_quarantined, StringComparer.Ordinal);
            remaining.Remove(modId);
            _quarantined = remaining;
        }
    }

    /// <summary>True while the systems of the mod must be skipped.</summary>
    internal bool IsQuarantined(string modId) => _quarantined.Contains(modId);
}
