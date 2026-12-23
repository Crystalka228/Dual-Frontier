using System;
using System.Reflection;

namespace DualFrontier.Core.Modding;

/// <summary>
/// An exception as a mod author or a player reads it: its type and its text. For a place that catches
/// whatever comes, code of a mod included. It returns text and keeps nothing: an exception that a mod
/// defined holds the load context of the mod.
/// </summary>
internal static class ExceptionText
{
    /// <summary>
    /// The type and the text of what went wrong. Reflection wraps the exception of a constructor it calls,
    /// and the wrapper says nothing about it, so the wrapped one is described. A type initializer that
    /// threw is named together with its reason.
    /// </summary>
    internal static string Describe(Exception exception)
    {
        Exception cause = exception;
        while (cause is TargetInvocationException { InnerException: { } wrapped })
            cause = wrapped;

        string text = $"{cause.GetType()}: {cause.Message}";
        return cause is TypeInitializationException { InnerException: { } reason }
            ? $"{text} {Describe(reason)}"
            : text;
    }
}
