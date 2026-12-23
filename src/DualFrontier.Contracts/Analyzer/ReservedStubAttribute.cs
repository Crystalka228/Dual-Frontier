using System;

namespace DualFrontier.Contracts.Analyzer;

/// <summary>
/// Marks a type, method, or property that exists before its implementation: it is present
/// in the structure and does nothing yet (CODING_STANDARDS section 5.1).
/// </summary>
/// <remarks>
/// The reason is mandatory, because a marker without one is a workaround (PA-002): the
/// constructor refuses an empty text. Rule DFL025_A asks a test class that refers to a marked
/// surface to declare it with a trait (ANALYZER_RULES section 1.1).
/// </remarks>
/// <seealso cref="ReservedStubPurpose"/>
[AttributeUsage(
    AttributeTargets.Class
    | AttributeTargets.Struct
    | AttributeTargets.Interface
    | AttributeTargets.Method
    | AttributeTargets.Property,
    AllowMultiple = false,
    Inherited = false)]
public sealed class ReservedStubAttribute : Attribute
{
    /// <summary>
    /// Why the surface exists before its implementation.
    /// </summary>
    public ReservedStubPurpose Purpose { get; }

    /// <summary>
    /// What the surface is for and what activates it: an open ledger row, or the section of
    /// the document whose design it awaits.
    /// </summary>
    public string Reason { get; }

    /// <summary>
    /// Creates the marker.
    /// </summary>
    /// <param name="purpose">Why the surface exists before its implementation.</param>
    /// <param name="reason">What it is for and what activates it.</param>
    /// <exception cref="ArgumentException"><paramref name="reason"/> is null, empty or
    /// whitespace.</exception>
    public ReservedStubAttribute(ReservedStubPurpose purpose, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException(
                "A reserved stub states a reason: what the surface is for and what activates it.",
                nameof(reason));
        }

        Purpose = purpose;
        Reason = reason;
    }
}
