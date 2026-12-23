using System.Collections.Generic;
using DualFrontier.DevBridge.Client.Verdicts;

namespace DualFrontier.DevBridge.Client.Runs;

/// <summary>How a run ended: its verdict and everything that went wrong in it, in the order seen.</summary>
public sealed record RunClosing(RunVerdict Verdict, int? ExitCode, long? Tick, IReadOnlyList<RunFailure> Failures)
{
    public bool Killed
    {
        get
        {
            foreach (RunFailure failure in Failures)
            {
                if (failure.Code == FailureCodes.EngineKilled)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
