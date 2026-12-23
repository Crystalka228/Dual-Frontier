using System;
using System.Threading;
using DualFrontier.Core.Diagnostics;

namespace DualFrontier.Core.Tests.Diagnostics;

/// <summary>
/// The entry point of this assembly, for the tests that need a process which ends in a bad way. The test host does
/// not call it.
/// </summary>
internal static class DyingProcess
{
    /// <summary>Enough that a thread has not put all of them out when the next statement ends the process.</summary>
    internal const int Lines = 100_000;

    internal const string Returns = "return";
    internal const string Throws = "throw";
    internal const string FailsFast = "fail-fast";

    private static int Main(string[] args)
    {
        for (int i = 1; i <= Lines; i++)
            EngineLog.Shared.Write(EngineLogLevel.Error, "dying", $"line {i}");

        switch (args.Length == 1 ? args[0] : "")
        {
            case Returns:
                return 0;
            case Throws:
                var simulation = new Thread(() => throw new InvalidOperationException("nobody catches this"));
                simulation.Start();
                simulation.Join();
                return 2;
            case FailsFast:
                EngineLog.Shared.FlushBeforeTheEnd();
                Environment.FailFast("a fail-fast");
                return 2;
            default:
                return 3;
        }
    }
}
