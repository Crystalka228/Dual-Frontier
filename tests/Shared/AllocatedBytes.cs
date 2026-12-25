using System;

namespace DualFrontier.Tests.Shared;

/// <summary>Measures what an action allocates on this thread.</summary>
internal static class AllocatedBytes
{
    /// <summary>
    /// The least that one of many runs allocates. A single run can say too much: the first one initializes, and a
    /// collection that the allocations of another thread cause can add the unused rest of this thread's buffer.
    /// </summary>
    /// <remarks>
    /// With each load context that is unloaded, the runtime empties its cache for calls of generic methods through an
    /// interface, and the next such call makes a table of some thousand bytes. The contexts that other tests have let go
    /// leave one behind the other on the finalizer thread, and a run that is longer than the time between two of them
    /// never finds the cache filled. So a run that has allocated is repeated only when they are gone.
    /// </remarks>
    public static long LeastOf(Action action)
    {
        long least = long.MaxValue;
        for (int i = 0; i < 50 && least > 0; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            action();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
            if (least > 0)
                GC.WaitForPendingFinalizers();
        }
        return least;
    }
}
