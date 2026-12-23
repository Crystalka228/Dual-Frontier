using System;
using System.Collections.Generic;
using System.Linq;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Replies;

namespace DualFrontier.DevBridge.Client.Verdicts;

/// <summary>Turns what a tool saw into a <see cref="RunFailure"/> in plain words.</summary>
public static class RunFailures
{
    // The exit code of a Launcher that refused to start.
    private const int RefusedStart = 1;

    /// <summary>
    /// The failure behind an answer, or null when the answer shows none: the call went well, or the
    /// engine refused it, which is a mistake of the caller or a condition of the moment. An ended process
    /// counts as one that nobody asked to end.
    /// </summary>
    public static RunFailure? Of<T>(BridgeResult<T> result, string where)
        => result.Outcome switch
        {
            BridgeOutcome.Lost when result.Loss!.EngineAlive => ConnectionLost(result.Loss, where),
            BridgeOutcome.Lost => Ended(result.Loss!.ExitCode, result.Loss.LogTail, where),
            BridgeOutcome.NotTaken => new RunFailure(
                FailureCodes.EngineHung, "the engine did not take the request", where, result.Message)
            {
                Thread = result.Thread,
            },
            BridgeOutcome.Unresponsive => new RunFailure(
                FailureCodes.EngineHung, "the engine stopped answering", where, result.Message)
            {
                Thread = result.Thread,
            },
            BridgeOutcome.Broken =>
                BridgeFailed("the bridge sent something the contract does not allow", result.Op, where, result.Message),
            BridgeOutcome.Refused when result.Status == DevBridgeStatus.FailProvider =>
                BridgeFailed("the bridge failed inside the engine", result.Op, where, result.Message),
            _ => null,
        };

    /// <summary>
    /// The engine process has ended. <paramref name="asked"/> says that it was asked to, which makes a failure
    /// of every end but one with exit code 0; the caller does not ask here about that one.
    /// </summary>
    public static RunFailure Ended(int? exitCode, IReadOnlyList<string> logTail, string where, bool asked = false)
    {
        (string code, string what) = ExitWords.KindOf(exitCode) switch
        {
            ExitKind.Unseen => (FailureCodes.ExitUnseen, asked
                ? "the engine ended when it was asked to, and nobody saw how"
                : "the engine is gone, and nobody saw how it ended"),
            ExitKind.Crash => (FailureCodes.EngineCrashed, "the engine crashed"),
            ExitKind.FromOutside => (FailureCodes.KilledFromOutside, "the engine was killed from outside"),
            ExitKind.Error => (FailureCodes.EngineExited, asked
                ? "the engine ended with an error when it was asked to stop"
                : "the engine ended with an error before it was asked to"),
            _ => (FailureCodes.EngineExited, "the engine ended before it was asked to"),
        };

        // What the log says last has nothing to do with a signal from somewhere else.
        if (code == FailureCodes.KilledFromOutside)
        {
            logTail = [];
        }

        string cause = CauseSentence(logTail);
        return new RunFailure(code, NameTheRefusal(what, exitCode, logTail), where, ExitWords.Explain(exitCode) + cause)
        {
            Evidence = EvidenceOf(exitCode, logTail),
        };
    }

    /// <summary>The process ended before it could be spoken to.</summary>
    public static RunFailure EndedAtTheStart(int exitCode, IReadOnlyList<string> logTail, string where)
    {
        string cause = CauseSentence(logTail);
        return new RunFailure(
            FailureCodes.StartFailed,
            NameTheRefusal("the engine ended before the bridge opened", exitCode, logTail),
            where,
            ExitWords.Explain(exitCode) + cause)
        {
            Evidence = EvidenceOf(exitCode, logTail),
        };
    }

    /// <summary>The tool itself failed, which is neither a wrong use nor known to be the engine's fault.</summary>
    public static RunFailure OfTheTool(Exception exception, string where)
        => new(
            FailureCodes.ToolFailed, "this tool itself failed", where, $"{exception.GetType().Name}: {exception.Message}");

    /// <summary>One failure for each reason, so that announcing one of them excuses no other.</summary>
    public static IReadOnlyList<RunFailure> Degraded(EngineStatus status, string where)
    {
        if (!status.Degraded)
        {
            return [];
        }

        if (status.Reasons.Count == 0)
        {
            return [new RunFailure(FailureCodes.Degraded, "the engine runs degraded", where, "it says no reason")];
        }

        return status.Reasons.Select(reason =>
        {
            // The reason says that the mod faulted; the message of the fault stands with the mod.
            string? message = status.Mods.FirstOrDefault(m => m.Id == reason.Mod)?.Fault;
            string fault = message is null ? reason.Fault : $"{reason.Fault}: {message}";
            return new RunFailure(
                FailureCodes.Degraded, "the engine runs degraded", where,
                $"{(reason.Mod is null ? "the engine" : "mod " + reason.Mod)} faulted at tick {reason.Tick}: {fault}");
        }).ToArray();
    }

    /// <summary>
    /// The engine said that it cannot start and is still there when the time for the start is over, so its
    /// release hangs. Null when it said nothing of the kind.
    /// </summary>
    public static RunFailure? StillThereAfterRefusal(IReadOnlyList<string> logTail, string where, TimeSpan waited)
        => RefusalIn(logTail) is string sentence
            ? new RunFailure(
                FailureCodes.StartFailed, $"the engine said that it cannot start and did not end: {sentence}", where,
                $"waited {waited.TotalSeconds:0} seconds; it hangs while it releases what it had begun")
            {
                // An announced refusal must not excuse the hang.
                Evidence = "the engine did not end after its refusal",
            }
            : null;

    /// <summary>
    /// What happened, with the sentence the Launcher gave when this computer or this folder cannot run the
    /// game: it says more than any word of the tool. An end with another exit code than the one that belongs
    /// to it is said as well.
    /// </summary>
    private static string NameTheRefusal(string what, int? exitCode, IReadOnlyList<string> logTail)
        => RefusalIn(logTail) is not string sentence ? what
            : exitCode == RefusedStart ? $"the engine cannot start: {sentence}"
            : $"{what}, after it said that it cannot start: {sentence}";

    private static string? RefusalIn(IReadOnlyList<string> logTail)
    {
        for (int i = logTail.Count - 1; i >= 0; i--)
        {
            string line = logTail[i].Trim();
            if (IsRefusal(line))
            {
                return line[CannotStartException.Marker.Length..].TrimStart();
            }
        }

        return null;
    }

    // The refusal is what was seen of this end only when the exit code says so too. With another code
    // something went wrong after it, and an announcement of the refusal must not excuse that.
    private static string EvidenceOf(int? exitCode, IReadOnlyList<string> logTail)
        => ExitWords.Fact(exitCode)
            + CauseSentence(exitCode == RefusedStart ? logTail : [.. logTail.Where(line => !IsRefusal(line.Trim()))]);

    private static bool IsRefusal(string line)
        => line.StartsWith(CannotStartException.Marker, StringComparison.Ordinal);

    /// <summary>
    /// The sentence that adds the cause of an end as the log names it, empty when it names none. An exception
    /// that was only logged is no cause: the engine went on after it.
    /// </summary>
    private static string CauseSentence(IReadOnlyList<string> logTail)
    {
        for (int i = logTail.Count - 1; i >= 0; i--)
        {
            string line = logTail[i].Trim();
            if (!IsLastWord(line))
            {
                continue;
            }

            for (int next = i + 1; next < logTail.Count; next++)
            {
                string more = logTail[next].Trim();
                bool goesOn = more.StartsWith("--->", StringComparison.Ordinal)
                    || more.StartsWith("what():", StringComparison.Ordinal)
                    || (next == i + 1 && line == "Process terminated.");
                if (!goesOn)
                {
                    break;
                }

                line += " " + more;
            }

            return $"; the log says: {line}";
        }

        return string.Empty;
    }

    // The launcher, the runtime (an unhandled exception, a fail-fast) and the C++ library, before they abort.
    private static bool IsLastWord(string line)
        => line.Contains("[FATAL]", StringComparison.Ordinal)
            || IsRefusal(line)
            || line.Contains("Unhandled exception", StringComparison.Ordinal)
            || line.StartsWith("Process terminated.", StringComparison.Ordinal)
            || line.StartsWith("terminate called", StringComparison.Ordinal);

    // The evidence names the operation of the contract, because many of them fail with the same message, and
    // not the call of the tool, because each begins with a HELLO.
    private static RunFailure BridgeFailed(string what, DevBridgeOp? op, string where, string message)
        => new(FailureCodes.BridgeFailed, what, where, message)
        {
            Evidence = op is null ? $"{what}: {message}" : $"{op}: {what}: {message}",
        };

    private static RunFailure ConnectionLost(EngineLoss loss, string where)
        => new(
            FailureCodes.ConnectionLost, "the connection to the engine ended and the engine still runs", where,
            loss.Detail);
}
