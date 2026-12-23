using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using AwesomeAssertions;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Sdk;
using Xunit;

namespace DualFrontier.Core.Interop.Tests;

/// <summary>
/// What systems of one phase do to one world at the same time without declaring it: they intern and
/// resolve strings, and they create composites, maps and sets
/// (CONCURRENCY_AND_MEMORY_MODEL section 3.1, world storage).
/// </summary>
/// <remarks>
/// A missing lock shows here as wrong content or as the death of the test process. A pass does not prove that
/// there is no race; that takes the native selftest under ThreadSanitizer.
/// </remarks>
public sealed class NativeWorldConcurrencyTests
{
    private const int ThreadCount = 8;
    private const int Rounds = 1000;

    [Fact]
    public void Strings_interned_by_several_threads_resolve_to_their_content_and_equal_ones_share_a_handle()
    {
        using NativeWorld world = new();
        StringHandle[][] shared = new StringHandle[ThreadCount][];
        StringHandle[][] own = new StringHandle[ThreadCount][];

        RunTogether(thread =>
        {
            shared[thread] = new StringHandle[Rounds];
            own[thread] = new StringHandle[Rounds];
            for (int i = 0; i < Rounds; i++)
            {
                shared[thread][i] = world.InternHandle(SharedText(i));
                own[thread][i] = world.InternHandle(OwnText(thread, i));
                Expect(SharedText(i), world.Resolve(shared[thread][i]));
                Expect(OwnText(thread, i / 2), world.Resolve(own[thread][i / 2]));
            }
        });

        for (int thread = 0; thread < ThreadCount; thread++)
        {
            shared[thread].Should().Equal(shared[0]);
            for (int i = 0; i < Rounds; i++)
            {
                Expect(OwnText(thread, i), world.Resolve(own[thread][i]));
            }
        }
        world.StringPoolCount.Should().Be((ThreadCount + 1) * Rounds, "each text is in the pool once");
    }

    [Fact]
    public void Collections_created_by_several_threads_are_distinct_and_keep_what_their_creator_wrote()
    {
        using NativeWorld world = new();
        EntityId entity = world.CreateEntity();
        NativeComposite<int>[][] composites = new NativeComposite<int>[ThreadCount][];
        NativeMap<int, int>[][] maps = new NativeMap<int, int>[ThreadCount][];
        NativeSet<int>[][] sets = new NativeSet<int>[ThreadCount][];

        RunTogether(thread =>
        {
            composites[thread] = new NativeComposite<int>[Rounds];
            maps[thread] = new NativeMap<int, int>[Rounds];
            sets[thread] = new NativeSet<int>[Rounds];
            for (int i = 0; i < Rounds; i++)
            {
                int value = thread * Rounds + i;
                composites[thread][i] = world.CreateComposite<int>();
                composites[thread][i].Add(entity, value);
                maps[thread][i] = world.CreateMap<int, int>();
                maps[thread][i].Set(value, value);
                sets[thread][i] = world.CreateSet<int>();
                sets[thread][i].Add(value);
            }
        });

        HashSet<uint> compositeIds = new();
        HashSet<uint> mapIds = new();
        HashSet<uint> setIds = new();
        for (int thread = 0; thread < ThreadCount; thread++)
        {
            for (int i = 0; i < Rounds; i++)
            {
                int value = thread * Rounds + i;
                NativeComposite<int> composite = composites[thread][i];
                compositeIds.Add(composite.CompositeId);
                mapIds.Add(maps[thread][i].MapId);
                setIds.Add(sets[thread][i].SetId);

                // Through the id again: an entry that the table lost would come back empty.
                NativeComposite<int> found = world.GetComposite<int>(composite.CompositeId);
                Expect(1, found.CountFor(entity));
                Expect(true, found.TryGetAt(entity, 0, out int inComposite));
                Expect(value, inComposite);
                Expect(true, world.GetKeyedMap<int, int>(maps[thread][i].MapId).TryGet(value, out int inMap));
                Expect(value, inMap);
                Expect(true, world.GetSet<int>(sets[thread][i].SetId).Contains(value));
            }
        }
        compositeIds.Should().HaveCount(ThreadCount * Rounds);
        mapIds.Should().HaveCount(ThreadCount * Rounds);
        setIds.Should().HaveCount(ThreadCount * Rounds);
    }

    private static string SharedText(int i) => $"shared.text.of.every.thread.{i}";

    private static string OwnText(int thread, int i) => $"text.of.thread.{thread}.{i}";

    // Cheap enough for the loop of a thread, where a fluent assertion would leave the threads little time together.
    private static void Expect<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"Expected '{expected}', got '{actual}'.");
        }
    }

    // An exception on a thread of its own would end the test process, so it is carried back.
    private static void RunTogether(Action<int> body)
    {
        ConcurrentQueue<Exception> failures = new();
        using Barrier start = new(ThreadCount);
        Thread[] threads = new Thread[ThreadCount];
        for (int t = 0; t < ThreadCount; t++)
        {
            int index = t;
            threads[t] = new Thread(() =>
            {
                start.SignalAndWait();
                try
                {
                    body(index);
                }
                catch (Exception failure)
                {
                    failures.Enqueue(failure);
                }
            });
            threads[t].Start();
        }
        foreach (Thread thread in threads)
        {
            thread.Join();
        }
        failures.Should().BeEmpty();
    }
}
