namespace DualFrontier.Runtime.Tests.Ui;

/// <summary>Measures what an action allocates on this thread.</summary>
internal static class AllocatedBytes
{
    /// <summary>
    /// The least that one of many runs allocates. A single run says too much: the first one initializes, and a
    /// collection that another test causes adds the unused rest of the thread's buffer to the count.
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
