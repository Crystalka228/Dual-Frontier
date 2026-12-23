using System;
using Microsoft.CodeAnalysis;

namespace DualFrontier.Analyzers.Rules.NativeBoundary;

/// <summary>
/// The namespaces where native interop may be declared, shared by DFK001 and
/// DFK002: <c>DualFrontier.Core.Interop</c> (the kernel) and
/// <c>DualFrontier.Runtime.Native</c> (Vulkan and the OS surface), with their
/// nested namespaces.
/// </summary>
/// <remarks>
/// ANALYZER_RULES section 6 (federated interop model).
/// </remarks>
internal static class SanctionedInteropSurface
{
    private static readonly string[] SanctionedRoots =
    {
        "DualFrontier.Core.Interop",
        "DualFrontier.Runtime.Native",
    };

    /// <summary>
    /// True if <paramref name="containingNamespace"/> is, or is nested under, a
    /// sanctioned interop root.
    /// </summary>
    public static bool IsSanctioned(INamespaceSymbol? containingNamespace)
    {
        if (containingNamespace is null || containingNamespace.IsGlobalNamespace)
        {
            return false;
        }

        string ns = containingNamespace.ToDisplayString();
        foreach (string root in SanctionedRoots)
        {
            if (ns == root || ns.StartsWith(root + ".", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
