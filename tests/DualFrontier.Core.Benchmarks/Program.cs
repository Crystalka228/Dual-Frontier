using System;
using System.Diagnostics;
using System.IO;
using BenchmarkDotNet.Running;
using DualFrontier.Contracts.Core;
using DualFrontier.Core.Benchmarks.Stress;
using DualFrontier.Core.Benchmarks.TickLoop;
using DualFrontier.Core.Interop;

namespace DualFrontier.Core.Benchmarks;

/// <summary>
/// The entry point of the benchmarks. Without arguments it takes a stopwatch over a few operations, which shows
/// that the wiring works and measures little. With BenchmarkDotNet, <c>--full</c> runs the kernel benchmarks,
/// <c>--bdn-stress</c> those of the schedulers and <c>--bdn-tick V&lt;n&gt;</c> the tick of one variant.
/// <c>--long-run V&lt;n&gt; [--ticks N]</c> runs one variant for many ticks and writes drift, collections and
/// allocations to a file.
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        if (Array.Exists(args, a => a == "--full"))
        {
            BenchmarkRunner.Run(new[]
            {
                typeof(NativeBulkAddBenchmark),
            });
            return 0;
        }

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--bdn-tick":
                    return RunBdnTick(args, i);
                case "--long-run":
                    return RunLongRun(args, i);
                case "--bdn-stress":
                    return RunBdnStress();
            }
        }

        RunSmoke();
        return 0;
    }

    private static int RunBdnStress()
    {
        BenchmarkRunner.Run(new[]
        {
            typeof(SchedulerStressBenchmarks),
            typeof(ModDependencyGraphBenchmarks),
        });
        return 0;
    }

    private static int RunBdnTick(string[] args, int flagIndex)
    {
        if (flagIndex + 1 >= args.Length)
        {
            Console.Error.WriteLine("--bdn-tick requires a variant argument (V1 / V2 / V3).");
            return 1;
        }
        string variant = args[flagIndex + 1];
        // The filter goes by the name of the method, such as TickV3_NativeBatched.
        string filter = variant switch
        {
            "V1"  => "*TickV1*",
            "V2"  => "*TickV2*",
            "V3"  => "*TickV3*",
            "all" => "*Tick*",
            _     => throw new ArgumentException($"Unknown variant '{variant}'."),
        };

        BenchmarkRunner.Run<TickLoopBenchmark>(args: new[] { "--filter", filter });
        return 0;
    }

    private static int RunLongRun(string[] args, int flagIndex)
    {
        if (flagIndex + 1 >= args.Length)
        {
            Console.Error.WriteLine("--long-run requires a variant argument (V1 / V2 / V3).");
            return 1;
        }
        string variant = args[flagIndex + 1];
        int tickCount = LongRunDriftRunner.DefaultTickCount;
        for (int j = 0; j < args.Length - 1; j++)
        {
            if (args[j] == "--ticks" && int.TryParse(args[j + 1], out int parsed) && parsed > 0)
            {
                tickCount = parsed;
                break;
            }
        }

        string outputPath = Path.Combine(Repository.Root, "docs", "benchmarks",
            $"k7-long-run-{variant}.csv");

        LongRunDriftRunner.Run(variant, tickCount, outputPath);
        return 0;
    }

    private static void RunSmoke()
    {
        const int n = 10_000;
        Console.WriteLine($"NativeWorld smoke benchmark — {n} entities");
        Console.WriteLine("  (run with --full to invoke BenchmarkDotNet)");
        Console.WriteLine();

        using var native = new NativeWorld();
        var nativeIds = new EntityId[n];
        var swNativeAdd = Stopwatch.StartNew();
        for (int i = 0; i < n; i++)
        {
            nativeIds[i] = native.CreateEntity();
            native.AddComponent(nativeIds[i], new BenchHealthComponent(i, 100));
        }
        swNativeAdd.Stop();

        long nativeSum = 0;
        var swNativeGet = Stopwatch.StartNew();
        for (int i = 0; i < n; i++)
        {
            native.TryGetComponent(nativeIds[i], out BenchHealthComponent c);
            nativeSum += c.Current;
        }
        swNativeGet.Stop();

        Console.WriteLine($"Add  {n} entities+components:  {swNativeAdd.Elapsed.TotalMilliseconds,8:F3} ms");
        Console.WriteLine($"Get  {n} components:           {swNativeGet.Elapsed.TotalMilliseconds,8:F3} ms");
        Console.WriteLine($"Checksum: {nativeSum}");
    }
}
