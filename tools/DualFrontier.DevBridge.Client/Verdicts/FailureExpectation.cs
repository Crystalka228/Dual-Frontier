using System;
using System.Collections.Generic;
namespace DualFrontier.DevBridge.Client.Verdicts;

/// <summary>
/// A failure the caller announced: its code and, to say which one of that kind, a piece of text that
/// its description or the log must contain.
/// </summary>
public sealed record FailureExpectation(string Code, string? Text)
{
    /// <summary>Reads <c>code</c> or <c>code:text</c>.</summary>
    public static bool TryParse(string value, out FailureExpectation? expectation)
    {
        int colon = value.IndexOf(':');
        string code = colon < 0 ? value : value[..colon];
        string? text = colon < 0 || colon == value.Length - 1 ? null : value[(colon + 1)..];
        expectation = null;
        foreach (string known in FailureCodes.All)
        {
            if (known == code)
            {
                expectation = new FailureExpectation(code, text);
                return true;
            }
        }

        return false;
    }

    /// <summary>What a caller announced, or null when nothing was.</summary>
    /// <exception cref="UsageException">The text names no failure.</exception>
    public static FailureExpectation? Parse(string? value)
    {
        if (value is null)
        {
            return null;
        }

        return TryParse(value, out FailureExpectation? expected)
            ? expected
            : throw new UsageException(
                $"\"{value}\" names no failure; the codes are {string.Join(", ", FailureCodes.All)}");
    }

    public bool Matches(RunFailure failure, IReadOnlyList<string> logTail)
    {
        if (failure.Code != Code)
        {
            return false;
        }

        if (Text is null || Contains(failure.What) || Contains(failure.Where) || Contains(failure.Why))
        {
            return true;
        }

        foreach (string line in logTail)
        {
            if (Contains(line))
            {
                return true;
            }
        }

        return false;
    }

    public override string ToString() => Text is null ? Code : $"{Code}:{Text}";

    private bool Contains(string value) => value.Contains(Text!, StringComparison.OrdinalIgnoreCase);
}
