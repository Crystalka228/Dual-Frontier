using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using DualFrontier.Core.Diagnostics;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;

namespace DualFrontier.Core.Tests.Diagnostics;

/// <summary>
/// The entry point of this assembly, for the tests that need a process which ends in a bad way. The test host does
/// not call it.
/// </summary>
internal static class DyingProcess
{
    /// <summary>At the pace of <see cref="SlowConsole"/>, far more than get out while the next statement ends the process.</summary>
    internal const int Lines = 100;

    internal const string Returns = "return";
    internal const string Throws = "throw";
    internal const string FailsFast = "fail-fast";
    internal const string CoreFault = "core-fault";

    private static int Main(string[] args)
    {
        Console.SetError(new SlowConsole(Console.Error));
        string end = args.Length == 1 ? args[0] : "";
        if (end == CoreFault)
            return DieOfACoreFault();

        for (int i = 1; i <= Lines; i++)
            EngineLog.Shared.Write(EngineLogLevel.Error, "dying", $"line {i}");

        switch (end)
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

    private static int DieOfACoreFault()
    {
        using Process self = Process.GetCurrentProcess();
        using var world = new NativeWorld();
        var core = new SystemExecutionContext("Core.System", SystemOrigin.Core, modId: null, new NullModFaultSink(), world);

        core.RouteFault(new InvalidOperationException("the core is broken"), out _);

        self.Kill();
        Thread.Sleep(Timeout.Infinite);
        return 2;
    }

    /// <summary>Slow enough that a line for which nobody waits is not out when the next statement runs.</summary>
    private sealed class SlowConsole(TextWriter console) : TextWriter
    {
        public override Encoding Encoding => console.Encoding;

        public override void WriteLine(string? value)
        {
            Thread.Sleep(5);
            console.WriteLine(value);
        }
    }
}
