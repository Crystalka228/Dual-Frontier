using System.Collections.Generic;
using System.Text.Json.Nodes;
using DualFrontier.DevBridge.Client.Verdicts;

namespace DualFrontier.DevBridge.Cli;

/// <summary>What a command has to say: a verdict or a wrong use, and its result.</summary>
internal sealed record Outcome
{
    public RunVerdict? Verdict { get; init; }

    public string? WrongUse { get; init; }

    public string Text { get; init; } = string.Empty;

    public JsonNode? Result { get; init; }

    /// <summary>Print where, why, the last picture and the log also when all went as intended.</summary>
    public bool Full { get; init; }

    public int ExitCode => Verdict?.ExitCode ?? 2;

    public static Outcome Wrong(string message) => new() { WrongUse = message };

    /// <summary>The first line is the verdict.</summary>
    public string ToText()
    {
        if (Verdict is null)
        {
            return $"WRONG USE: {WrongUse}\n";
        }

        string head = Full || Verdict.Kind != VerdictKind.AsIntended ? Verdict.Describe(Full ? 20 : 30) : Verdict.Line + "\n";
        return Text.Length == 0 ? head : head + Text.TrimEnd('\n') + "\n";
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
        if (Result is not null)
        {
            all["result"] = Result;
        }

        return all.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }) + "\n";
    }
}
