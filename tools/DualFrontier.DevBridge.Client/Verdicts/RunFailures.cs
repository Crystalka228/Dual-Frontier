using System.Collections.Generic;
using System.Linq;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Replies;

namespace DualFrontier.DevBridge.Client.Verdicts;

/// <summary>Turns what a tool saw into a <see cref="RunFailure"/> in plain words.</summary>
public static class RunFailures
{
    /// <summary>
    /// The failure behind an answer, or null when the answer shows none: the call went well, or the
    /// engine refused it, which is a mistake of the caller or a condition of the moment.
    /// </summary>
    public static RunFailure? Of<T>(BridgeResult<T> result, string where)
        => result.Outcome switch
        {
            BridgeOutcome.Lost => Loss(result.Loss!, where),
            BridgeOutcome.NotTaken => new RunFailure(
                FailureCodes.EngineHung, "the engine does not take requests", where, result.Message),
            BridgeOutcome.Unresponsive => new RunFailure(
                FailureCodes.EngineHung, "the engine stopped answering", where, result.Message),
            BridgeOutcome.Broken => new RunFailure(
                FailureCodes.BridgeFailed, "the bridge sent something the contract does not allow", where, result.Message),
            BridgeOutcome.Refused when result.Status == DevBridgeStatus.FailProvider => new RunFailure(
                FailureCodes.BridgeFailed, "the bridge failed inside the engine", where, result.Message),
            _ => null,
        };

    /// <summary>The engine process ended, or was found to have ended, without being asked to.</summary>
    public static RunFailure Ended(int? exitCode, IReadOnlyList<string> logTail, string where)
        => exitCode == 0
            ? new RunFailure(
                FailureCodes.EngineExited, "the engine ended before it was asked to", where,
                ExitWords.Explain(exitCode) + Cause(logTail))
            : new RunFailure(
                FailureCodes.EngineCrashed, "the engine crashed", where, ExitWords.Explain(exitCode) + Cause(logTail));

    public static RunFailure Degraded(EngineStatus status, string where)
    {
        string why = string.Join(
            "; ",
            status.Reasons.Select(r => $"{(r.Mod is null ? "the engine" : "mod " + r.Mod)} faulted at tick {r.Tick}: {r.Fault}"));
        return new RunFailure(
            FailureCodes.Degraded, "the engine runs degraded", where, why.Length == 0 ? "it says no reason" : why);
    }

    /// <summary>The line of the log that says most about an end, as a sentence to add; empty without one.</summary>
    internal static string Cause(IReadOnlyList<string> logTail)
    {
        for (int i = logTail.Count - 1; i >= 0; i--)
        {
            string line = logTail[i];
            if (line.Contains("[FATAL]") || line.Contains("Unhandled exception") || line.Contains("Exception:"))
            {
                return $"; the log says: {line.Trim()}";
            }
        }

        return string.Empty;
    }

    private static RunFailure Loss(EngineLoss loss, string where)
        => loss.EngineAlive
            ? new RunFailure(
                FailureCodes.ConnectionLost, "the connection to the engine ended and the engine still runs", where,
                loss.Detail + Cause(loss.LogTail))
            : Ended(loss.ExitCode, loss.LogTail, where);
}
