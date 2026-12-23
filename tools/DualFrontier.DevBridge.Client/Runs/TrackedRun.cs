using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Imaging;
using DualFrontier.DevBridge.Client.Replies;
using DualFrontier.DevBridge.Client.Verdicts;

namespace DualFrontier.DevBridge.Client.Runs;

/// <summary>
/// A run over several calls: what counts as a failure of it, what earlier calls saw, and the verdicts. A
/// tool asks here and keeps no rule of its own about what is a breakage. With a store every change that a
/// later process must know is written there; without one the run lives in this object.
/// </summary>
public sealed class TrackedRun
{
    private const int LogLines = 40;

    private static readonly TimeSpan SettleAfterEnd = TimeSpan.FromSeconds(10);

    private readonly RunStore? _store;

    private TrackedRun(EngineRun run, KeptRun state, RunStore? store)
    {
        Run = run;
        State = state;
        _store = store;
    }

    public EngineRun Run { get; }

    public KeptRun State { get; }

    private FailureExpectation? Expected => FailureExpectation.Parse(State.Expect);

    /// <summary>A run that was kept, possibly by another process.</summary>
    public static TrackedRun Open(KeptRun state, RunStore? store = null)
        => new(EngineRun.Open(state.RunDirectory, new ProcessIdentity(state.KeeperPid, state.KeeperStart)), state, store);

    /// <summary>A run that has just started, with the failure announced for it. Not yet saved.</summary>
    public static TrackedRun Begin(EngineRun run, FailureExpectation? expected, RunStore? store = null)
        => new(
            run,
            new KeptRun
            {
                RunDirectory = run.Directory,
                KeeperPid = run.Keeper.Pid,
                KeeperStart = run.Keeper.StartTime,
                Expect = expected?.ToString(),
            },
            store);

    /// <summary>The verdict of a start that did not lead to a run.</summary>
    public static RunVerdict NeverStarted(EngineRun run, RunFailure failure, FailureExpectation? expected, string where)
        => RunVerdict.Judge([failure], expected, runEnded: true, "started", where, null, run.LogTail(LogLines));

    /// <summary>Leaves the verdict that closes a run beside its logs.</summary>
    public static void WriteVerdict(EngineRun run, RunVerdict verdict)
        => File.WriteAllText(Path.Combine(run.Directory, "verdict.txt"), verdict.Describe());

    /// <summary>
    /// Judges a comparison of two pictures. A difference nobody asked for is a failure of the run, and so is a
    /// picture that stays the same when a change was asked for; a difference that was asked for is as intended.
    /// Without a run nothing is kept.
    /// </summary>
    public static PictureVerdict JudgePictures(
        TrackedRun? run, ImageComparison comparison, long maxDifferentPixels, bool expectDifference,
        string actualName, string referencePath, string? differencePath, string? lastFrame)
    {
        bool same = comparison.Matches(maxDifferentPixels);
        string where = $"comparing {actualName} with {referencePath}";
        string why = comparison.Summary + (differencePath is null ? "" : $"; the difference is drawn in {differencePath}");
        RunFailure? failure = (same, expectDifference) switch
        {
            (false, false) => new RunFailure(
                FailureCodes.ImagesDiffer, "the picture differs from the reference", where, why),
            (true, true) => new RunFailure(
                FailureCodes.ImagesUnchanged, "the picture stayed the same although a change was announced", where, why),
            _ => null,
        };
        string intended = same
            ? $"the pictures match: {comparison.Summary}"
            : $"the pictures differ, as announced: {comparison.Summary}";
        RunVerdict verdict = RunVerdict.Judge(
            failure is null ? [] : [failure], run?.Expected, runEnded: false, intended, where, lastFrame,
            run?.Run.LogTail(LogLines) ?? []);

        if (run is not null && failure is not null)
        {
            run.State.Add(failure);
            run.Save();
        }

        return new PictureVerdict(same, verdict);
    }

    public void Save() => _store?.Save(State);

    /// <summary>The verdict of a call that went well.</summary>
    public RunVerdict AsIntended(string intended, string where)
        => RunVerdict.Judge([], Expected, runEnded: false, intended, where, State.LastFrame, []);

    /// <summary>Keeps the failure an answer shows, if it shows one.</summary>
    public RunFailure? Note<T>(BridgeResult<T> answer, string where)
    {
        RunFailure? failure = RunFailures.Of(answer, where);
        if (failure is not null)
        {
            State.Add(failure);
        }

        return failure;
    }

    /// <summary>
    /// What an answer that is not a success means: a refusal, which leaves the run as it was, or a failure,
    /// which is kept and judged.
    /// </summary>
    public CallProblem Explain<T>(BridgeResult<T> answer, string during)
    {
        if (answer.IsOk)
        {
            throw new InvalidOperationException("A successful answer is no problem.");
        }

        string where = State.Tick is long tick ? $"during `{during}`, after tick {tick}" : $"during `{during}`";
        if (Note(answer, where) is not RunFailure failure)
        {
            string explanation = answer.Message.Length == 0 ? "it gave no reason" : answer.Message;
            return new CallProblem(
                answer.Status == DevBridgeStatus.CondBusy
                    ? $"the engine is busy, try again: {explanation}"
                    : $"the engine refused ({answer.Status}): {explanation}",
                null);
        }

        Save();
        return new CallProblem(null, Judge(failure));
    }

    /// <summary>An engine that is gone without being asked: the first call that saw it tells where.</summary>
    public async Task<RunVerdict> DiedAsync(string where)
    {
        int? code = await Run.WaitForExitAsync(SettleAfterEnd).ConfigureAwait(false);
        RunFailure failure = RunFailures.Ended(code, Run.LogTail(LogLines), where);
        failure = State.Failures.Find(f => f.Code == failure.Code) ?? failure;
        State.Add(failure);
        Save();
        return Judge(failure);
    }

    /// <summary>The verdict of a status; a degraded engine is a failure of the run.</summary>
    public RunVerdict Health(EngineStatus status, string seenBy)
    {
        State.Tick = status.Tick;
        if (!status.Degraded)
        {
            Save();
            return AsIntended("the engine is healthy", $"tick {status.Tick}");
        }

        RunFailure degraded = RunFailures.Degraded(status, $"seen by `{seenBy}`");
        State.Add(degraded);
        Save();
        return Judge(degraded);
    }

    /// <summary>Keeps a picture as the last one of the run and returns its path.</summary>
    public string Keep(FrameImage frame)
    {
        string path = Path.Combine(Run.Directory, "last-frame.png");
        frame.SavePng(path);
        State.LastFrame = path;
        return path;
    }

    /// <summary>
    /// Ends the engine and judges the whole run: what earlier calls saw and what the stop sees. The verdict is
    /// written beside the logs and the store forgets the run. The client stays the caller's to dispose.
    /// </summary>
    public async Task<RunClosing> StopAsync(
        DevBridgeClient? client, TimeSpan quitTimeout, CancellationToken cancellation = default)
    {
        StopReport report = await Run.StopAsync(client, quitTimeout, cancellation).ConfigureAwait(false);
        if (report.LastFrame is not null)
        {
            Keep(report.LastFrame);
        }

        foreach (RunFailure failure in report.Failures)
        {
            // The same death seen by an earlier call is told once.
            if (!State.Failures.Exists(f => f.Code == failure.Code))
            {
                State.Add(failure);
            }
        }

        long? tick = report.Status?.Tick ?? State.Tick;
        RunVerdict verdict = Close(
            "the engine stopped when asked", tick is null ? "the whole run" : $"the whole run, {tick} ticks");
        return new RunClosing(verdict, report.ExitCode, tick, State.Failures);
    }

    /// <summary>Ends an engine that did not end in the time there was, and judges the run.</summary>
    public async Task<RunClosing> ForceAsync(string where, string why)
    {
        Run.Kill();
        await Run.CloseAsync().ConfigureAwait(false);
        State.Add(new RunFailure(FailureCodes.EngineKilled, "the engine had to be killed", where, why));
        return new RunClosing(Close("the engine stopped", where), Run.ExitCode, State.Tick, State.Failures);
    }

    /// <summary>The verdict of one call that saw <paramref name="failure"/>; an announced one is not yet due.</summary>
    public RunVerdict Judge(RunFailure failure)
        => RunVerdict.Judge(
            [failure], Expected, runEnded: false, failure.What, failure.Where, State.LastFrame, Run.LogTail(LogLines));

    private RunVerdict Close(string intended, string where)
    {
        RunVerdict verdict = RunVerdict.Judge(
            State.Failures, Expected, runEnded: true, intended, where, State.LastFrame, Run.LogTail(LogLines));
        WriteVerdict(Run, verdict);
        _store?.Clear();
        return verdict;
    }
}
