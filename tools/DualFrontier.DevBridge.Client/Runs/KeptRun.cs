using System;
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

    /// <summary>The last tick that an answer named. It counts the ticks of <see cref="Scene"/> only.</summary>
    public long? Tick { get; set; }

    /// <summary>
    /// The scene of <see cref="Tick"/>, as the engine counts them. It can be lower than that count, because only a
    /// status tells the number. Once a tick is noted it is 1 at least, also before the first scene; 0 in a record
    /// without a tick or without the number.
    /// </summary>
    public int Scene { get; set; }

    /// <summary>
    /// A stop has asked the engine to quit. Kept because that stop may be interrupted before it sees the end,
    /// which is then still an end that was asked for.
    /// </summary>
    public bool QuitAsked { get; set; }

    /// <summary>This process has changed <see cref="QuitAsked"/>, and the file does not say so yet.</summary>
    internal bool QuitIsUnwritten { get; set; }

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

        KeepTheSeenEnd(known, failure);
        return Failures[known];
    }

    /// <summary>
    /// Notes the tick that an answer named, before the record is read again. <paramref name="scene"/> is null for an
    /// answer that does not say in which scene.
    /// </summary>
    public void NoteTick(long tick, int? scene = null)
    {
        // The ticks of one scene only rise, so a lower one is of a later scene. Whoever names a tick has seen a scene: with
        // 0 another command that knows the number would win with an earlier tick of the same scene.
        Scene = scene ?? Math.Max(1, tick < Tick ? Scene + 1 : Scene);
        Tick = tick;
    }

    /// <summary>Notes that the engine was asked to quit, or that it did not take the request.</summary>
    public void NoteQuit(bool asked)
    {
        QuitAsked = asked;
        QuitIsUnwritten = true;
    }

    /// <summary>
    /// Takes over what another command has kept since this one read the run: two may work on it at once. No
    /// failure held here changes its place.
    /// </summary>
    public void TakeOver(KeptRun written)
    {
        HashSet<int> matched = new();
        foreach (RunFailure failure in written.Failures)
        {
            int same = Failures.FindIndex(f => f.IsEqualButForItsCourse(failure));
            while (same >= 0 && !matched.Add(same))
            {
                same = Failures.FindIndex(same + 1, f => f.IsEqualButForItsCourse(failure));
            }

            if (same < 0)
            {
                // What is written came first, so what this process holds may be that failure seen again.
                same = Failures.FindIndex(failure.IsSeenAgainIn);
                if (same < 0)
                {
                    same = Failures.Count;
                    Failures.Add(failure);
                }

                KeepTheSeenEnd(same, failure);
                matched.Add(same);
            }
            else if (Failures[same] != failure)
            {
                Failures[same] = Failures[same] with
                {
                    Over = Failures[same].Over || failure.Over,
                    BridgeAnswered = Failures[same].BridgeAnswered || failure.BridgeAnswered,
                };
            }
        }

        KilledByTool |= written.KilledByTool;
        LastFrame ??= written.LastFrame;
        if (Tick is null || written.Scene > Scene || (written.Scene == Scene && written.Tick > Tick))
        {
            Tick = written.Tick;
            Scene = written.Scene;
        }

        if (!QuitIsUnwritten)
        {
            QuitAsked = written.QuitAsked;
        }
    }

    /// <summary>Notes what an answer from <paramref name="thread"/> shows of the hangs and losses so far; true when that is new.</summary>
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
            else if (Failures[i] is { Code: FailureCodes.EngineHung, Over: false, BridgeAnswered: false })
            {
                Failures[i] = Failures[i] with { BridgeAnswered = true };
                changed = true;
            }
        }

        return changed;
    }

    // The keeper can be slower than the first call that finds the process gone.
    private void KeepTheSeenEnd(int at, RunFailure same)
    {
        if (Failures[at].Code == FailureCodes.ExitUnseen && same.Code != FailureCodes.ExitUnseen)
        {
            Failures[at] = same;
        }
    }
}
