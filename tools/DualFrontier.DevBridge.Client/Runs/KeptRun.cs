using System.Collections.Generic;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Verdicts;

namespace DualFrontier.DevBridge.Client.Runs;

/// <summary>The run that is kept between calls.</summary>
public sealed record KeptRun
{
    public required string RunDirectory { get; init; }

    public required int KeeperPid { get; init; }

    public required ulong KeeperStart { get; init; }

    /// <summary>With <see cref="Display"/>, what a stop ends when the run directory and its record are gone.</summary>
    public ProcessIdentity? Engine { get; init; }

    public ProcessIdentity? Display { get; init; }

    /// <summary>The failure announced at the start, as written.</summary>
    public string? Expect { get; init; }

    public string? LastFrame { get; set; }

    public long? Tick { get; set; }

    /// <summary>
    /// A stop has asked the engine to quit. Kept because that stop may be interrupted before it sees the end,
    /// which is then still an end that was asked for.
    /// </summary>
    public bool QuitAsked { get; set; }

    /// <summary>A stop has killed the engine, or was about to: an end by SIGKILL is its own work.</summary>
    public bool KilledByTool { get; set; }

    /// <summary>What went wrong in earlier calls; the verdict of the stop judges it with the rest.</summary>
    public List<RunFailure> Failures { get; init; } = new();

    /// <summary>Keeps a failure and returns it as the run holds it, which is the earlier one when it is seen again.</summary>
    public RunFailure Add(RunFailure failure)
    {
        int known = Failures.FindIndex(f => f.IsSeenAgainIn(failure));
        if (known < 0)
        {
            Failures.Add(failure);
            return failure;
        }

        // The keeper can be slower than the first call that finds the process gone.
        if (Failures[known].Code == FailureCodes.ExitUnseen && failure.Code != FailureCodes.ExitUnseen)
        {
            Failures[known] = failure;
        }

        return Failures[known];
    }

    /// <summary>
    /// Takes over what another command has kept since this one read the run: two may work on it at once.
    /// </summary>
    public void TakeOver(KeptRun written)
    {
        foreach (RunFailure failure in written.Failures)
        {
            if (!Failures.Exists(f => f with { Over = failure.Over } == failure))
            {
                Add(failure);
            }
        }

        KilledByTool |= written.KilledByTool;
    }

    /// <summary>Notes what an answer from <paramref name="thread"/> shows to have ended; true when there was such a thing.</summary>
    public bool Answered(EngineThread thread)
    {
        bool changed = false;
        for (int i = 0; i < Failures.Count; i++)
        {
            if (Failures[i].IsEndedByAnswerOf(thread))
            {
                Failures[i] = Failures[i] with { Over = true };
                changed = true;
            }
        }

        return changed;
    }
}
