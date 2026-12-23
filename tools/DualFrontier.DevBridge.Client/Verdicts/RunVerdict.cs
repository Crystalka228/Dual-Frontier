using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
namespace DualFrontier.DevBridge.Client.Verdicts;

/// <summary>The judgement that closes a run, or one command of it.</summary>
public sealed record RunVerdict(
    VerdictKind Kind,
    string What,
    string Where,
    string Why,
    string? LastFrame,
    IReadOnlyList<string> LogTail)
{
    public string Label => Kind switch
    {
        VerdictKind.AsIntended => "AS INTENDED",
        VerdictKind.ExpectedFailure => "EXPECTED FAILURE",
        _ => "BREAKAGE",
    };

    /// <summary>The first line of every output.</summary>
    public string Line => $"{Label}: {What}";

    public int ExitCode => Kind switch
    {
        VerdictKind.AsIntended => 0,
        VerdictKind.ExpectedFailure => 3,
        _ => 1,
    };

    /// <summary>
    /// What a front end prints: the first line alone when all went as intended, else and with
    /// <paramref name="full"/> also the place, the cause, the last picture and the end of the log.
    /// </summary>
    public string Text(bool full) => full ? Describe(20) : Kind != VerdictKind.AsIntended ? Describe(30) : Line + "\n";

    /// <summary>The verdict of a tool that failed before it knew of a run.</summary>
    public static RunVerdict BeforeAnyRun(Exception exception) => Judge(
        [RunFailures.OfTheTool(exception, "before any run was known")], null, runEnded: false, "", "", null, []);

    /// <summary>The verdict with its place, cause, last picture and the end of the log.</summary>
    public string Describe(int logLines = int.MaxValue)
    {
        StringBuilder text = new StringBuilder(Line).Append('\n');
        text.Append("  where: ").Append(Where).Append('\n');
        text.Append("  why: ").Append(Why).Append('\n');
        text.Append("  last frame: ").Append(LastFrame ?? "none was taken").Append('\n');
        if (LogTail.Count == 0)
        {
            text.Append("  log: none\n");
        }
        else
        {
            text.Append("  end of the log:\n");
            for (int i = Math.Max(0, LogTail.Count - logLines); i < LogTail.Count; i++)
            {
                text.Append("    | ").Append(LogTail[i]).Append('\n');
            }
        }

        return text.ToString();
    }

    /// <summary>
    /// Judges <paramref name="failures"/>, in the order they were seen, against the announced one. The
    /// announcement excuses the first failure that it fits and no other. With <paramref name="runEnded"/> the
    /// run is over, so an announced failure that did not happen is itself a breakage.
    /// <paramref name="intended"/> and <paramref name="where"/> are said when nothing went wrong.
    /// </summary>
    public static RunVerdict Judge(
        IReadOnlyList<RunFailure> failures,
        FailureExpectation? expected,
        bool runEnded,
        string intended,
        string where,
        string? lastFrame,
        IReadOnlyList<string> logTail)
    {
        if (failures.Count > 0)
        {
            return JudgeShown(failures, failures, expected, lastFrame, logTail);
        }

        return expected is not null && runEnded
            ? new RunVerdict(
                VerdictKind.Breakage, $"the announced failure did not happen: {expected}", where,
                $"the run was announced to end with {expected} and nothing of the kind was seen", lastFrame, logTail)
            : new RunVerdict(VerdictKind.AsIntended, intended, where, "nothing went wrong", lastFrame, logTail);
    }

    /// <summary>
    /// Judges what one call saw, <paramref name="shown"/>, which is part of <paramref name="failures"/>: an
    /// earlier call may have used up the announcement.
    /// </summary>
    public static RunVerdict JudgeShown(
        IReadOnlyList<RunFailure> failures,
        IReadOnlyList<RunFailure> shown,
        FailureExpectation? expected,
        string? lastFrame,
        IReadOnlyList<string> logTail)
    {
        RunFailure? excused = expected is null ? null : failures.FirstOrDefault(expected.Matches);
        RunFailure? worst = shown.FirstOrDefault(f => !ReferenceEquals(f, excused));
        if (worst is null)
        {
            return Of(VerdictKind.ExpectedFailure, excused!, $"{excused!.Why} (announced: {expected})", lastFrame, logTail);
        }

        string announced = expected is null ? ""
            : excused is null ? $" (announced was {expected})"
            : $" (announced was {expected}, which came too: {excused.What}, {excused.Where})";
        return Of(VerdictKind.Breakage, worst, worst.Why + announced, lastFrame, logTail);
    }

    private static RunVerdict Of(
        VerdictKind kind, RunFailure failure, string why, string? lastFrame, IReadOnlyList<string> logTail)
        => new(kind, failure.What, failure.Where, why, lastFrame, logTail);
}
