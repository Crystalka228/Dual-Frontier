using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DualFrontier.Analyzers.Rules.NativeBoundary;


/// <summary>
/// DFK002: reports a <c>[DllImport]</c> or <c>[LibraryImport]</c> method declared
/// outside <see cref="SanctionedInteropSurface"/>.
/// </summary>
/// <remarks>
/// K-L2; ANALYZER_RULES section 1.1 (rule registry).
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DFK002PInvokeBindingsAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "DFK002";

    private static readonly LocalizableString Title =
        "К-L2 P/Invoke bindings — interop через canonical Core.Interop surface only";

    private static readonly LocalizableString MessageFormat =
        "Ad-hoc [DllImport] or non-canonical interop outside DualFrontier.Core.Interop: {0}";

    private static readonly LocalizableString Description =
        "Per К-L2, native interop is centralized в DualFrontier.Core.Interop; ad-hoc " +
        "[DllImport] declarations или [LibraryImport] sources outside this assembly violate " +
        "К-L2.";

    private const string Category = "DualFrontier.NativeBoundary";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: Title,
        messageFormat: MessageFormat,
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: Description,
        helpLinkUri: "https://github.com/Crystalka228/Dual-Frontier/blob/main/docs/architecture/ANALYZER_RULES.md#dfk002");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterSymbolAction(AnalyzePInvokeMethod, SymbolKind.Method);
    }

    private const string DllImportFqn = "System.Runtime.InteropServices.DllImportAttribute";
    private const string LibraryImportFqn = "System.Runtime.InteropServices.LibraryImportAttribute";

    private static void AnalyzePInvokeMethod(SymbolAnalysisContext context)
    {
        var method = (IMethodSymbol)context.Symbol;

        bool isPInvoke = false;
        foreach (AttributeData attribute in method.GetAttributes())
        {
            string? fqn = attribute.AttributeClass?.ToDisplayString();
            if (fqn == DllImportFqn || fqn == LibraryImportFqn)
            {
                isPInvoke = true;
                break;
            }
        }

        if (!isPInvoke || SanctionedInteropSurface.IsSanctioned(method.ContainingNamespace))
        {
            return;
        }

        Location location = method.Locations.Length > 0 ? method.Locations[0] : Location.None;
        string ns = method.ContainingNamespace is { IsGlobalNamespace: false } declared
            ? declared.ToDisplayString()
            : "<global>";

        context.ReportDiagnostic(Diagnostic.Create(
            Rule,
            location,
            $"'{method.Name}' declares P/Invoke in non-sanctioned namespace '{ns}'"));
    }
}
