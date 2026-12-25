using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
/// later process must know is written there; without one the run lives in this object. A verdict never says
/// better than what was seen, and a file that cannot be written changes none: it becomes a note.
/// </summary>
/// <remarks>
/// Another command may stop the run meanwhile. So the store is read again before an end is judged: an end that
/// the other asked for is none of the failures of the run, and a run that it has closed is not written again.
/// </remarks>
public sealed class TrackedRun
{
    private const int LogLines = 40;

    private static readonly TimeSpan SettleAfterEnd = TimeSpan.FromSeconds(10);

    private readonly RunStore? _store;
    private readonly FileNotes _notes;

    // Whether the store holds the run, which it does from the first save on until somebody closes it.
    private bool _kept;
    private bool _closedByAnother;

    private TrackedRun(EngineRun run, KeptRun state, RunStore? store, bool kept, FileNotes? notes)
    {
        Run = run;
        State = state;
        _store = store;
        _kept = kept;
        _notes = notes ?? new FileNotes();
    }

    public EngineRun Run { get; }

    public KeptRun State { get; }

    /// <summary>What to say of a run that another command has closed; null as long as nobody has.</summary>
    public string? ClosedByAnother => _closedByAnother
        ? $"another stop has closed the run {Run.Directory}" +
          (File.Exists(VerdictPath) ? $"; its verdict is in {VerdictPath}" : "")
        : null;

    private string VerdictPath => Path.Combine(Run.Directory, "verdict.txt");

    private FailureExpectation? Expected => FailureExpectation.Parse(State.Expect);

    private RunFailure? Hang => State.Failures.Find(f => f.Code == FailureCodes.EngineHung && !f.Over);

    /// <summary>A run that was kept, possibly by another process.</summary>
    public static TrackedRun Open(KeptRun state, RunStore? store = null, FileNotes? notes = null)
        => new(
            EngineRun.Open(
                state.RunDirectory, new ProcessIdentity(state.KeeperPid, state.KeeperStart), state.Engine, state.Display),
            state, store, kept: store is not null, notes);

    /// <summary>A run that has just started, with the failure announced for it. Not yet saved.</summary>
    public static TrackedRun Begin(
        EngineRun run, DevBridgeClient? client, FailureExpectation? expected, RunStore? store = null,
        FileNotes? notes = null)
    {
        TrackedRun tracked = new(
            run,
            new KeptRun
            {
                RunDirectory = run.Directory,
                KeeperPid = run.Keeper.Pid,
                KeeperStart = run.Keeper.StartTime,
                Engine = run.Engine,
                Display = run.Display,
                Expect = expected?.ToString(),
            },
            store,
            kept: false,
            notes);
        if (client is not null)
        {
            tracked.Watch(client);
        }

        return tracked;
    }

    /// <summary>
    /// Judges a comparison of two pictures. A difference nobody asked for is a failure of the run, and so is a
    /// picture that stays the same when a change was asked for; a difference that was asked for is as intended.
    /// Without a run nothing is kept. The difference is drawn at <paramref name="drawAt"/>.
    /// </summary>
    public static PictureVerdict JudgePictures(
        TrackedRun? run, ImageComparison comparison, long maxDifferentPixels, bool expectDifference,
        PicturePair pair, string drawAt, string? lastFrame, FileNotes notes)
    {
        string? drawn = comparison.Difference is FrameImage difference
            && notes.Try($"the picture of the difference is not at {drawAt}", () => difference.SavePng(drawAt))
                ? drawAt
                : null;
        bool same = comparison.Matches(maxDifferentPixels);
        string where = pair.Description;
        string why = comparison.Summary + (drawn is null ? "" : $"; the difference is drawn in {drawn}");
        string evidence = $"{pair.Files}: {comparison.Summary}";
        RunFailure? failure = (same, expectDifference) switch
        {
            (false, false) => new RunFailure(
                FailureCodes.ImagesDiffer, "the picture differs from the reference", where, why) { Evidence = evidence },
            (true, true) => new RunFailure(
                FailureCodes.ImagesUnchanged, "the picture stayed the same although a change was announced", where, why)
            {
                Evidence = evidence,
            },
            _ => null,
        };
        if (failure is not null)
        {
            return new PictureVerdict(
                same,
                run is not null
                    ? run.Judge(run.Keep(failure))
                    : RunVerdict.Judge([failure], null, runEnded: false, failure.What, where, lastFrame, []),
                drawn);
        }

        string intended = same
            ? $"the pictures match: {comparison.Summary}"
            : $"the pictures differ, as announced: {comparison.Summary}";
        return new PictureVerdict(
            same, RunVerdict.Judge([], null, runEnded: false, intended, where, lastFrame, []), drawn);
    }

    /// <summary>Writes the run for later processes; false when they will not know of the last change.</summary>
    public bool Save() => Save(null);

    /// <summary>Writes a file of the run beside its logs; false, and a note, when that fails.</summary>
    public bool Write(string path, FrameImage picture)
        => _notes.Try($"the picture is not at {path}", () => picture.SavePng(path));

    /// <summary>Attaches to the engine of the run. What goes wrong is not judged here.</summary>
    public async Task<BridgeResult<DevBridgeClient>> AttachAsync(
        DevBridgeClientOptions options, CancellationToken cancellation = default)
    {
        BridgeResult<DevBridgeClient> connected = await DevBridgeClient
            .ConnectAsync(Run.SocketPath, options, Run, cancellation)
            .ConfigureAwait(false);
        if (connected.IsOk)
        {
            Watch(connected.Value!);
        }

        return connected;
    }

    /// <summary>The verdict of a call that went well.</summary>
    public RunVerdict AsIntended(string intended, string where)
        => RunVerdict.Judge([], Expected, runEnded: false, intended, where, State.LastFrame, []);

    /// <summary>Keeps the failure an answer shows, if it shows one, and returns it as the run holds it.</summary>
    public RunFailure? Note<T>(BridgeResult<T> answer, string where)
    {
        RunFailure? failure = answer.Outcome != BridgeOutcome.Lost ? RunFailures.Of(answer, where)
            : !answer.Loss!.EngineAlive ? EndOf(answer.Loss.ExitCode, where)

            // An engine that is quitting closes its end first.
            : !Reread() || State.QuitAsked ? null
            : RunFailures.Of(answer, where);
        return failure is null ? null : Keep(failure);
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

        if (Note(answer, During(during)) is RunFailure failure)
        {
            return new CallProblem(null, Judge(failure));
        }

        if (answer.Outcome == BridgeOutcome.Lost)
        {
            return EndedByAStop(answer.Loss!.EngineAlive);
        }

        string explanation = answer.Message.Length == 0 ? "it gave no reason" : answer.Message;
        return new CallProblem(
            answer.Status == DevBridgeStatus.CondBusy
                ? $"the engine is busy, try again: {explanation}"
                : $"the engine refused ({answer.Status}): {explanation}",
            null);
    }

    /// <summary>What a call has to say that finds no engine; the first one that saw a death tells where.</summary>
    public async Task<CallProblem> GoneAsync(string where)
    {
        int? code = await Run.WaitForExitAsync(SettleAfterEnd).ConfigureAwait(false);
        return EndOf(code, where) is RunFailure failure
            ? new CallProblem(null, Judge(Keep(failure)))
            : EndedByAStop(engineAlive: false);
    }

    /// <summary>The verdict of a status; every reason of a degraded engine is a failure of the run.</summary>
    public RunVerdict Health(EngineStatus status, string seenBy)
    {
        NoteTick(status);
        IReadOnlyList<RunFailure> degraded = KeepDegraded(status, $"seen by `{seenBy}`");
        if (degraded.Count > 0)
        {
            return Judge(degraded);
        }

        Save();
        return AsIntended("the engine is healthy", $"tick {status.Tick}");
    }

    /// <summary>The verdict of a step that was answered: as intended only when every tick asked for was run.</summary>
    public RunVerdict Stepped(int asked, SimState sim)
    {
        State.NoteTick(sim.Tick);
        if (sim.TicksRun != asked)
        {
            return Judge(Keep(new RunFailure(
                FailureCodes.StepShort, $"the step ran {sim.TicksRun} of {asked} ticks", $"a step up to tick {sim.Tick}",
                $"the engine is now {sim.Pause}; one that shuts down or takes the pause itself ends a step early")
            {
                Evidence = $"ran {sim.TicksRun} of {asked} ticks up to tick {sim.Tick}, {sim.Pause}",
            }));
        }

        Save();
        return AsIntended($"stepped: ran {sim.TicksRun} ticks, tick {sim.Tick}, {sim.Pause}", $"tick {sim.Tick}");
    }

    /// <summary>The verdict of a pause that was taken or released, by what the engine says of it.</summary>
    public RunVerdict Paused(bool asked, SimState sim)
    {
        State.NoteTick(sim.Tick);
        if (sim.PausedByBridge != asked)
        {
            return Judge(Keep(new RunFailure(
                FailureCodes.BridgeFailed,
                asked ? "the pause was asked for and not taken" : "the release of the pause was asked for and not done",
                $"tick {sim.Tick}", $"the engine answered that it did so and is {sim.Pause}")));
        }

        Save();
        return AsIntended($"{(asked ? "paused" : "released the pause")}: tick {sim.Tick}, {sim.Pause}", $"tick {sim.Tick}");
    }

    /// <summary>
    /// Checks a start that was to be paused; the failure when the pause was not seen, which is one also when
    /// the engine only would not say.
    /// </summary>
    public RunFailure? CheckStartedPaused(BridgeResult<SimState> read)
    {
        const string Where = "reading the state after the start";
        if (!read.IsOk)
        {
            return Note(read, Where) ?? Keep(new RunFailure(
                FailureCodes.StartFailed, "the engine runs and does not say whether it is paused", Where,
                $"it refused ({read.Status}): {read.Message}"));
        }

        State.NoteTick(read.Value!.Tick);
        return read.Value.PausedByBridge
            ? null
            : Keep(new RunFailure(
                FailureCodes.StartFailed, "the engine runs and is not paused as it was asked to be", Where,
                $"tick {read.Value.Tick}, {read.Value.Pause}"));
    }

    /// <summary>
    /// Checks a start into the main menu by the status of the engine, which needs no scene; the failure when a scene
    /// runs there, or when the engine would not say.
    /// </summary>
    public RunFailure? CheckStartedInTheMenu(BridgeResult<EngineStatus> read)
    {
        const string Where = "reading the status after the start";
        if (!read.IsOk)
        {
            return Note(read, Where) ?? Keep(new RunFailure(
                FailureCodes.StartFailed, "the engine runs and does not say whether it is in its main menu", Where,
                $"it refused ({read.Status}): {read.Message}"));
        }

        EngineStatus status = read.Value!;
        NoteTick(status);
        return !status.Scene.Running
            ? null
            : Keep(new RunFailure(
                FailureCodes.StartFailed, "the engine runs a scene and not its main menu, which it was asked for", Where,
                $"scene {status.Scene.Started} runs, at tick {status.Tick}"));
    }

    /// <summary>The verdict of a start that led to a run; <paramref name="paused"/> is its state when it waits.</summary>
    public RunVerdict Started(SimState? paused)
        => AsIntended(
            "the engine runs on a virtual display" + (paused is null ? "" : $", paused at tick {paused.Tick}"),
            "after the start");

    /// <summary>
    /// The verdict of a start that <see cref="CheckStartedInTheMenu"/> found in the main menu. A pause that was asked
    /// for is not looked at, because without a scene there is nothing that could be paused, and the engine refuses
    /// the question; the verdict says so.
    /// </summary>
    public RunVerdict StartedInTheMenu(bool pauseAsked)
        => AsIntended(
            "the engine runs on a virtual display, in its main menu" +
            (pauseAsked ? "; no scene runs, so its pause was not checked: it holds the first scene at tick 0" : ""),
            "after the start");

    /// <summary>
    /// The verdict of a start that did not lead to a run. The processes have ended; nothing is left to stop.
    /// </summary>
    public RunVerdict NeverStarted(RunFailure failure)
    {
        State.Add(failure);
        return Close("started", failure.Where) ?? Judge(failure);
    }

    /// <summary>
    /// The last lines of the log. A dead engine, or one that does not answer, still has its file, and what kept
    /// the engine from answering is judged like in every other call.
    /// </summary>
    public async Task<LogReading> ReadLogAsync(
        Func<Task<BridgeResult<DevBridgeClient>>> attach, int lines, string? filter, string during,
        CancellationToken cancellation = default)
    {
        RunVerdict? problem;
        if (Run.EngineAlive)
        {
            BridgeResult<DevBridgeClient> connected = await attach().ConfigureAwait(false);
            BridgeResult<IReadOnlyList<string>> tail = connected.IsOk
                ? await connected.Value!.LogTailAsync(lines, filter, cancellation).ConfigureAwait(false)
                : connected.As<IReadOnlyList<string>>();
            if (tail.IsOk)
            {
                return new LogReading(AsIntended($"{tail.Value!.Count} lines from the engine", "log"), tail.Value, true);
            }

            problem = Explain(tail, during).Verdict;
        }
        else
        {
            problem = (await GoneAsync($"before `{during}`").ConfigureAwait(false)).Verdict;
        }

        string ended = _closedByAnother ? "; another stop has closed the run"
            : (State.QuitAsked || State.KilledByTool) && !Run.EngineAlive ? "; the engine has ended, as a stop asked it to"
            : "";
        IReadOnlyList<string> file = Run.LogTail(lines, filter);
        return new LogReading(problem ?? AsIntended($"{file.Count} lines from the log file{ended}", "log"), file, false);
    }

    /// <summary>Keeps a picture as the last one of the run.</summary>
    public void Keep(FrameImage frame)
    {
        string path = Path.Combine(Run.Directory, "last-frame.png");

        // A picture says 0 also where no scene runs, so that is no news of a scene.
        if (frame.Tick is long tick && (tick > 0 || State.Tick is null))
        {
            State.NoteTick(tick);
        }

        Save(() =>
        {
            if (Write(path, frame))
            {
                State.LastFrame = path;
            }
        });
    }

    /// <summary>
    /// Ends the engine and judges the whole run: what earlier calls saw and what the stop sees. The verdict is
    /// written beside the logs and the store forgets the run. Null, and nothing done, when another tool holds
    /// the bridge and the options do not force the end, and also when another command has closed the run
    /// (<see cref="ClosedByAnother"/>). Without a <paramref name="client"/>, which stays the caller's, it
    /// attaches here.
    /// </summary>
    /// <remarks>
    /// Everything is kept as soon as it is known, so that a stop after an interrupted one judges the same run.
    /// </remarks>
    public async Task<RunClosing?> StopAsync(
        DevBridgeClient? client, StopOptions options, CancellationToken cancellation = default)
    {
        if (!Run.EngineAlive)
        {
            return await EndedAsync("before the stop", cancellation).ConfigureAwait(false);
        }

        RunFailure? obstacle = null;
        string why = "it could not be asked to quit";
        DevBridgeClient? own = null;
        try
        {
            if (client is null)
            {
                BridgeResult<DevBridgeClient> connected =
                    await AttachAsync(options.Client, cancellation).ConfigureAwait(false);
                client = own = connected.Value;
                if (!connected.IsOk)
                {
                    obstacle = Note(connected, "attaching for the stop");
                    if (!Reread())
                    {
                        return null;
                    }

                    if (obstacle is null && !State.QuitAsked)
                    {
                        if (connected.Status == DevBridgeStatus.CondBusy && !options.Force)
                        {
                            return null;
                        }

                        why = $"it could not be asked to quit: {connected.Message}";
                    }
                }
            }

            if (client is not null)
            {
                client.Options = options.Client;
                (obstacle, why) = await AskToQuitAsync(client, why, cancellation).ConfigureAwait(false);
            }
        }
        finally
        {
            if (own is not null)
            {
                await own.DisposeAsync().ConfigureAwait(false);
            }
        }

        int? code = await Run
            .WaitForExitAsync(State.QuitAsked ? options.QuitTimeout : TimeSpan.Zero, cancellation)
            .ConfigureAwait(false);
        if (code is null && Run.EngineAlive)
        {
            Kill(
                obstacle ?? Hang,
                "stopping it",
                State.QuitAsked
                    ? $"it did not end within {options.QuitTimeout.TotalSeconds:0} seconds of being asked to quit"
                    : why);
        }

        return await EndedAsync("stopping it", cancellation).ConfigureAwait(false);
    }

    /// <summary>Ends an engine that did not end in the time there was, and judges the run.</summary>
    public async Task<RunClosing> ForceAsync(string where, string why)
    {
        if (Run.EngineAlive)
        {
            Kill(Hang, where, why);
        }

        return await EndedAsync(where, CancellationToken.None).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The run was closed by another command.");
    }

    /// <summary>
    /// The verdict of a call in which the tool itself failed. Nothing is known then of what the call was to
    /// find out, so the run cannot end as intended.
    /// </summary>
    public RunVerdict ToolFailed(Exception exception, string during)
        => Judge(Keep(RunFailures.OfTheTool(exception, During(during))));

    /// <summary>
    /// The verdict of one call that saw <paramref name="failure"/>, which the run has kept; an announced
    /// failure is not yet due.
    /// </summary>
    public RunVerdict Judge(RunFailure failure) => Judge([failure]);

    private RunVerdict Judge(IReadOnlyList<RunFailure> shown)
        => RunVerdict.JudgeShown(State.Failures, shown, Expected, State.LastFrame, Run.LogTail(LogLines));

    // Whether that stop still goes on or was interrupted cannot be seen here.
    private CallProblem EndedByAStop(bool engineAlive) => new(
        ClosedByAnother
        ?? (State.KilledByTool ? "a stop has already killed the engine"
            : "a stop has already asked the engine to end" + (engineAlive ? ", which it is doing" : ", and it has ended"))
        + "; if that stop was interrupted, stop the run again for its verdict",
        null);

    // Without a scene the engine names tick 0, and what was last seen of one stays true.
    private void NoteTick(EngineStatus status)
    {
        if (status.Scene.Running)
        {
            State.NoteTick(status.Tick, status.Scene.Started);
        }
    }

    private string During(string call)
        => State.Tick is long tick ? $"during `{call}`, after tick {tick}" : $"during `{call}`";

    private RunFailure Keep(RunFailure failure)
    {
        RunFailure kept = State.Add(failure);
        int at = State.Failures.FindIndex(f => ReferenceEquals(f, kept));
        Save();
        if (_closedByAnother)
        {
            _notes.Add("the verdict of the run does not know what this command saw, because another stop has closed the run");
        }

        // The save can bring news of this very failure.
        return State.Failures[at];
    }

    // The first save makes the run known to other commands; after that one of them may have closed it, and
    // then nothing is written. What else is to be written into the run is done first.
    private bool Save(Action? first)
    {
        if (_store is null || !_kept)
        {
            first?.Invoke();
        }

        return _store is null
            || (_notes.Try("a later command will not know what this one saw, because the run was not saved", () =>
                {
                    if (_kept)
                    {
                        _closedByAnother = !_store.Update(State, first);
                    }
                    else
                    {
                        _store.Save(State);
                        _kept = true;
                    }
                })
                && !_closedByAnother);
    }

    // Takes over what other commands have written of the run; false when one of them has closed it.
    private bool Reread()
    {
        if (_store is not null && _kept)
        {
            _notes.Try("what other commands saw is not known, because the run was not read", () =>
                _closedByAnother = !_store.TryTakeOver(State));
        }

        return !_closedByAnother;
    }

    private void NoteQuit(bool asked)
    {
        State.NoteQuit(asked);
        Save();
    }

    private IReadOnlyList<RunFailure> KeepDegraded(EngineStatus status, string where)
        => RunFailures.Degraded(status, where).Select(Keep).ToArray();

    // The engine has ended: what is wrong with that, or null when it is what a stop asked for or did itself,
    // here or in another command.
    private RunFailure? EndOf(int? exitCode, string where)
    {
        if (!Reread() || (State.QuitAsked && exitCode == 0) || (State.KilledByTool && exitCode is null or ExitWords.Killed))
        {
            return null;
        }

        RunFailure failure = RunFailures.Ended(
            exitCode, Run.LogTail(EngineRun.CauseLines), State.QuitAsked ? "shutting down" : where, State.QuitAsked);
        return exitCode is null && !Directory.Exists(Run.Directory)
            ? failure with { Why = $"{failure.Why}; the run directory {Run.Directory} is gone, and its record with it" }
            : failure;
    }

    private void Watch(DevBridgeClient client)
    {
        client.Answered = Answered;
        client.Declined = Declined;
        Answered(DevBridgeOp.Hello);
    }

    private void Answered(DevBridgeOp op)
    {
        EngineThread thread = EngineThreads.Of(op);
        if (State.Answered(thread))
        {
            Save();
        }

        // Quit is served by the same thread and in order: an engine that does more there was never reached by
        // the request of the stop that was interrupted.
        if (State.QuitAsked && thread == EngineThread.Main && op != DevBridgeOp.Quit)
        {
            NoteQuit(false);
        }
    }

    // A refusal comes from the bridge as often as from the thread that was asked, so it speaks for the bridge.
    private void Declined()
    {
        if (State.Answered(EngineThread.Any))
        {
            Save();
        }
    }

    // Returns what kept the engine from being asked, or null, and the sentence for a kill without a failure.
    private async Task<(RunFailure? Obstacle, string Why)> AskToQuitAsync(
        DevBridgeClient client, string why, CancellationToken cancellation)
    {
        // The status first: it needs no thread but the bridge's own, so its silence is the silence of everything.
        BridgeResult<EngineStatus> state = await client.StatusAsync(cancellation).ConfigureAwait(false);
        RunFailure? noState = Note(state, "reading the status at the stop");
        if (state.IsOk)
        {
            NoteTick(state.Value!);
            KeepDegraded(state.Value!, "seen at the stop");
        }

        if (client.ConnectionEnded || state.Outcome == BridgeOutcome.Unresponsive)
        {
            return (noState, why);
        }

        BridgeResult<FrameImage> picture = await client.CaptureFrameAsync(cancellation).ConfigureAwait(false);
        RunFailure? noPicture = Note(picture, "taking the last picture");
        if (picture.IsOk)
        {
            Keep(picture.Value!);
        }

        // The thread that has the picture in hand and does not answer would have to take the request to quit.
        // A picture that only was not taken keeps nothing else from being asked.
        if (client.ConnectionEnded || picture.Outcome == BridgeOutcome.Unresponsive)
        {
            return (noPicture, why);
        }

        // Before the request goes out: this process may not live to see the answer. Another stop may have asked
        // already, and a refusal of this request takes nothing back of that one.
        Reread();
        bool askedBefore = State.QuitAsked;
        NoteQuit(true);
        BridgeResult<bool> quit = await client.QuitAsync(cancellation).ConfigureAwait(false);
        if (quit.IsOk || quit.Outcome == BridgeOutcome.Lost)
        {
            return (null, why);
        }

        NoteQuit(askedBefore);
        RunFailure? refused = Note(quit, "asking the engine to quit");
        return (refused, $"it refused to quit ({quit.Status}): {quit.Message}");
    }

    private void Kill(RunFailure? reason, string where, string why)
    {
        Reread();
        bool killedBefore = State.KilledByTool;

        // Before the kill, for the same reason as the request to quit.
        State.KilledByTool = true;
        if (reason is null && !killedBefore)
        {
            State.Add(new RunFailure(FailureCodes.EngineKilled, "the engine had to be killed", where, why));
        }

        Save();
        Run.Kill();
    }

    // Null when another command has closed the run.
    private async Task<RunClosing?> EndedAsync(string where, CancellationToken cancellation)
    {
        int? code = await Run.WaitForExitAsync(SettleAfterEnd, cancellation).ConfigureAwait(false);
        if (EndOf(code, where) is RunFailure failure)
        {
            Keep(failure);
        }

        await Run.CloseAsync(cancellation).ConfigureAwait(false);
        RunVerdict? verdict = Close(
            "the engine stopped when asked",
            State.Tick is not long tick ? "the whole run"
                : State.Scene > 1 ? $"the whole run, up to tick {tick} of the last scene"
                : $"the whole run, {tick} ticks");
        if (verdict is null)
        {
            return null;
        }

        bool killed = State.KilledByTool && code is null or ExitWords.Killed;
        return new RunClosing(verdict, code, State.Tick, State.Failures, killed);
    }

    // Of several commands that close the run at once one gives the verdict; the others get null.
    private RunVerdict? Close(string intended, string where)
    {
        RunVerdict? verdict = null;
        void GiveVerdict()
        {
            verdict = RunVerdict.Judge(
                State.Failures, Expected, runEnded: true, intended, where, State.LastFrame, Run.LogTail(LogLines));
            _notes.Try($"the verdict is not at {VerdictPath}", () => File.WriteAllText(VerdictPath, verdict.Describe()));
        }

        if (_store is not null && _kept)
        {
            _notes.Try("the run is over and still looks unfinished to the next command", () =>
                _closedByAnother = !_store.Close(State, GiveVerdict));
        }

        // Also when the state directory could not even be locked.
        if (verdict is null && !_closedByAnother)
        {
            GiveVerdict();
        }

        return verdict;
    }
}
