using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using DualFrontier.DevBridge.Client.Verdicts;

namespace DualFrontier.DevBridge.Cli;

/// <summary>What a command has to say: a verdict or a wrong use, and its result.</summary>
internal sealed record Outcome
{
    public RunVerdict? Verdict { get; init; }

    public string? WrongUse { get; init; }

    /// <summary>What could not be written, said below the verdict.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    public string Text { get; init; } = string.Empty;

    public JsonNode? Result { get; init; }

    /// <summary>Print where, why, the last picture and the log also when all went as intended.</summary>
    public bool Full { get; init; }

    public int ExitCode => Verdict?.ExitCode ?? 2;

    public static Outcome Wrong(string message) => new() { WrongUse = message };

    /// <summary>The tool itself failed before it knew of a run.</summary>
    public static Outcome OfTheTool(Exception exception)
        => new()
        {
            Verdict = RunVerdict.Judge(
                [RunFailures.OfTheTool(exception, "before any run was known")], null, runEnded: false, "", "", null, []),
        };

    /// <summary>The first line is the verdict.</summary>
    public string ToText()
    {
        string head = Verdict is null ? $"WRONG USE: {WrongUse}\n"
            : Full || Verdict.Kind != VerdictKind.AsIntended ? Verdict.Describe(Full ? 20 : 30)
            : Verdict.Line + "\n";
        string notes = string.Concat(Notes.Select(note => $"NOT WRITTEN: {note}\n"));
        return head + notes + (Text.Length == 0 ? "" : Text.TrimEnd('\n') + "\n");
    }

    /// <summary>One object, the verdict first.</summary>
    public string ToJson()
    {
        JsonObject verdict = new();
        if (Verdict is null)
        {
            verdict["kind"] = "wrong-use";
            verdict["line"] = $"WRONG USE: {WrongUse}";
            verdict["what"] = WrongUse;
        }
        else
        {
            JsonArray log = new();
            if (Full || Verdict.Kind != VerdictKind.AsIntended)
            {
                foreach (string line in Verdict.LogTail)
                {
                    log.Add(line);
                }
            }

            verdict["kind"] = Verdict.Kind switch
            {
                VerdictKind.AsIntended => "as-intended",
                VerdictKind.ExpectedFailure => "expected-failure",
                _ => "breakage",
            };
            verdict["line"] = Verdict.Line;
            verdict["what"] = Verdict.What;
            verdict["where"] = Verdict.Where;
            verdict["why"] = Verdict.Why;
            verdict["lastFrame"] = Verdict.LastFrame;
            verdict["logTail"] = log;
        }

        JsonObject all = new() { ["verdict"] = verdict };
        if (Notes.Count > 0)
        {
            all["notWritten"] = new JsonArray(Notes.Select(note => (JsonNode)JsonValue.Create(note)!).ToArray());
        }

        if (Result is not null)
        {
            all["result"] = Result;
        }

        return all.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }) + "\n";
    }
}
