using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using DualFrontier.Application.Bridge;
using DualFrontier.Application.Loop;
using DualFrontier.Core.Diagnostics;
using DualFrontier.Modding.Tests.Menu;
using DualFrontier.Runtime.Graphics;

namespace DualFrontier.Modding.Tests.Loop;

/// <summary>
/// The entry point of this assembly, for the tests of what a game still says when it ends in a bad way, and for
/// <see cref="ChangedModFiles"/>. The test host does not call it.
/// </summary>
internal static class DyingGame
{
    /// <summary>At the pace of <see cref="SlowConsole"/>, far more than get out while the next statement ends the process.</summary>
    internal const int Lines = 100;

    internal const string FailedLoop = "failed-loop";
    internal const string MissedFence = "missed-fence";
    internal const string LostDevice = "lost-device";

    private static int Main(string[] args)
    {
        if (args is [ChangedModFiles.Command, var when, var how])
            return ChangedModFiles.Run(when, how);

        Console.SetError(new SlowConsole(Console.Error));
        switch (args.Length == 1 ? args[0] : "")
        {
            case FailedLoop:
                DieInTheReleaseAfterAFailedLoop();
                return 2;
            case MissedFence:
                SayMuch();
                EngineComposer.CreateSession(
                    new PresentationBridge(), EmptyDistribution.Manifest, AppContext.BaseDirectory,
                    new ShutdownTransactionHooks { SimFenceOverride = _ => false }).Dispose();
                return 2;
            case LostDevice:
                SayMuch();
                new DeviceLossBoundary(beforeTheEnd: () => EngineLog.Shared.FlushBeforeTheEnd()).RunGuarded(
                    7, () => throw new DeviceLostException(new DeviceLostContext(VulkanCall.QueueSubmit)));
                return 2;
            default:
                return 3;
        }
    }

    private static void SayMuch()
    {
        for (int i = 1; i <= Lines; i++)
            EngineLog.Shared.Write(EngineLogLevel.Error, "dying", $"line {i}");
    }

    // The release of the session can end the process, so the reason has to be out when it begins.
    private static void DieInTheReleaseAfterAFailedLoop()
    {
        using Process self = Process.GetCurrentProcess();
        Launcher.Program.RunThenRelease(
            () => throw new InvalidOperationException("frame boom"),
            () =>
            {
                self.Kill();
                Thread.Sleep(Timeout.Infinite);
            },
            () => { });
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
