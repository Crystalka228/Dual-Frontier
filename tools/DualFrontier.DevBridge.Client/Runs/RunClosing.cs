using System.Collections.Generic;
using DualFrontier.DevBridge.Client.Verdicts;

namespace DualFrontier.DevBridge.Client.Runs;

/// <summary>
/// How a run ended: its verdict and everything that went wrong in it, in the order seen. <c>Killed</c> says
/// that the tool ended the engine by force; it is among the failures only when no other one is the reason.
/// </summary>
public sealed record RunClosing(
    RunVerdict Verdict, int? ExitCode, long? Tick, IReadOnlyList<RunFailure> Failures, bool Killed)
{
    /// <summary>How the engine ended, in a few words.</summary>
    public string Ending => Killed ? "killed by this tool"
        : ExitCode switch
        {
            null => "nobody saw how",
            0 => "cleanly",
            _ => "not cleanly",
        };
}
