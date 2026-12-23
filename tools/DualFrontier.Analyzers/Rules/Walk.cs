using System;
using System.Collections.Generic;
using System.Threading;

namespace DualFrontier.Analyzers.Rules;

/// <summary>
/// The one place where a rule follows links from symbol to symbol. An analyzer runs inside the compiler and
/// the editor on code that may be wrong or half written, so a walk without an end would hang the build or
/// take all memory. Each walk here ends: it stops when the build is cancelled, and beyond its limit it
/// throws. The compiler reports that as AD0001, which breaks the build and names the rule; a rule that gave
/// up in silence would look like one that found nothing.
/// </summary>
public static class Walk
{
    /// <summary>The longest chain a rule follows, such as the base classes of a type.</summary>
    public const int MaxChain = 1_000;

    /// <summary>The most links a rule looks at in one graph.</summary>
    public const int MaxLinks = 100_000;

    /// <summary>
    /// <paramref name="start"/>, what <paramref name="next"/> gives for it, and so on until null. A chain that
    /// comes back to itself ends at the limit.
    /// </summary>
    public static IEnumerable<T> Chain<T>(
        T? start, Func<T, T?> next, CancellationToken cancellation, int limit = MaxChain) where T : class
    {
        int steps = 0;
        for (T? node = start; node is not null; node = next(node))
        {
            cancellation.ThrowIfCancellationRequested();
            if (++steps > limit)
                throw TooFar(limit);
            yield return node;
        }
    }

    /// <summary>
    /// Every node that can be reached from <paramref name="start"/>, itself included, each once and the near
    /// ones first. Cycles and nodes with several ways to them are no harm. The limit counts links and not
    /// nodes, because time goes into links, and no more nodes than links are remembered.
    /// </summary>
    public static IEnumerable<T> Graph<T>(
        T start,
        Func<T, IEnumerable<T>> next,
        IEqualityComparer<T> comparer,
        CancellationToken cancellation,
        int limit = MaxLinks)
    {
        var seen = new HashSet<T>(comparer) { start };
        var waiting = new Queue<T>();
        waiting.Enqueue(start);
        int links = 0;
        while (waiting.Count > 0)
        {
            T node = waiting.Dequeue();
            yield return node;
            foreach (T target in next(node))
            {
                cancellation.ThrowIfCancellationRequested();
                if (++links > limit)
                    throw TooFar(limit);
                if (seen.Add(target))
                    waiting.Enqueue(target);
            }
        }
    }

    private static InvalidOperationException TooFar(int limit)
        => new($"The walk of an analyzer rule passed its limit of {limit} steps. Either the code holds a cycle the " +
               "rule does not expect, or the rule follows more than it needs.");
}
