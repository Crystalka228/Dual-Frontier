using System;
using System.Collections.Generic;
using System.Reflection;

namespace DualFrontier.Core.Modding;

/// <summary>
/// An exception as a mod author or a player reads it: its type, its text and its causes, on one line. For a
/// place that catches whatever comes, code of a mod included. It returns text and keeps nothing: an
/// exception that a mod defined holds the load context of the mod.
/// </summary>
internal static class ExceptionText
{
    private const int MaxDepth = 3;
    private const int MaxCausesOfOne = 3;

    /// <summary>
    /// The type and the text of what went wrong, then those of the causes behind it. A cause whose text is
    /// already there is not repeated. Reflection wraps the exception of a constructor it calls, and the
    /// wrapper says nothing about it, so the wrapped one stands in its place.
    /// </summary>
    internal static string Describe(Exception exception)
    {
        Exception described = LookThrough(exception);
        return WithCauses(TypeAndText(described), described, MaxDepth);
    }

    private static string WithCauses(string text, Exception exception, int depth)
    {
        if (depth == 0) return text;

        IReadOnlyList<Exception> causes = exception switch
        {
            AggregateException several => several.InnerExceptions,
            { InnerException: { } one } => [one],
            _ => [],
        };
        for (int i = 0; i < causes.Count && i < MaxCausesOfOne; i++)
        {
            Exception cause = LookThrough(causes[i]);
            string said = OneLine(cause.Message);
            if (said.Length == 0 || !text.Contains(said, StringComparison.Ordinal))
                text = $"{text} -- caused by {TypeAndText(cause)}";
            text = WithCauses(text, cause, depth - 1);
        }
        return causes.Count > MaxCausesOfOne
            ? $"{text} -- and {causes.Count - MaxCausesOfOne} more"
            : text;
    }

    private static Exception LookThrough(Exception exception)
    {
        while (exception is TargetInvocationException { InnerException: { } wrapped })
            exception = wrapped;
        return exception;
    }

    private static string TypeAndText(Exception exception)
    {
        string text = exception.Message;

        // The message of an aggregate ends with the texts of all it holds, without their types.
        if (exception is AggregateException several)
        {
            string held = "";
            foreach (Exception inner in several.InnerExceptions)
                held += $" ({inner.Message})";
            if (text.EndsWith(held, StringComparison.Ordinal))
                text = text.Substring(0, text.Length - held.Length);
        }
        return $"{exception.GetType()}: {OneLine(text)}";
    }

    private static string OneLine(string? text) => (text ?? "").ReplaceLineEndings(" ").Trim();
}
