using System;

namespace DualFrontier.Tests.Shared;

/// <summary>Measures what an action allocates on this thread.</summary>
internal static class AllocatedBytes
{
    /// <summary>
    /// The least that one of many runs allocates. A single run can say too much: the first one initializes, and a
    /// collection that the allocations of another thread cause can add the unused rest of this thread's buffer to the
    /// count, some thousand bytes.
    /// </summary>
    public static long LeastOf(Action action)
    {
        long least = long.MaxValue;
        for (int i = 0; i < 50 && least > 0; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            action();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        return least;
    }
}
