using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace DualFrontier.Analyzers.Rules.Architecture;

/// <summary>
/// DFK011: reports <c>new ManagedWorld(...)</c>, matched by type name, in a
/// namespace that does not contain <c>Test</c>: a second world beside
/// <c>NativeWorld</c>. A second <c>NativeWorld</c> is not detected.
/// </summary>
/// <remarks>
/// K-L11; ANALYZER_RULES section 1.1 (rule registry).
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DFK011NativeWorldSsotAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "DFK011";

    private static readonly LocalizableString DiagTitle =
        "К-L11 NativeWorld SSoT — single instance authoritative for world state";

    private static readonly LocalizableString MessageFormat =
        "Multiple NativeWorld instantiation or alternate world surface: {0}";

    private static readonly LocalizableString Description =
        "Per К-L11, NativeWorld is instantiated once per process at bootstrap; managed " +
        "consumers observe through the canonical handle. Repeated instantiation, shadow " +
        "world types, or per-system world caches violate К-L11.";

    private const string Category = "DualFrontier.Architecture";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: DiagTitle,
        messageFormat: MessageFormat,
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: Description,
        helpLinkUri: "https://github.com/Crystalka228/Dual-Frontier/blob/main/docs/architecture/ANALYZER_RULES.md#dfk011");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterOperationAction(AnalyzeObjectCreation, OperationKind.ObjectCreation);
    }

    private const string ShadowWorldTypeName = "ManagedWorld";

    private static void AnalyzeObjectCreation(OperationAnalysisContext context)
    {
        var creation = (IObjectCreationOperation)context.Operation;
        if (creation.Type?.Name != ShadowWorldTypeName)
        {
            return;
        }

        string ns = context.ContainingSymbol?.ContainingNamespace?.ToDisplayString() ?? string.Empty;
        if (ns.Contains("Test"))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Rule,
            creation.Syntax.GetLocation(),
            $"'{ShadowWorldTypeName}' shadow-world reintroduced in production — NativeWorld is the SSoT"));
    }
}
