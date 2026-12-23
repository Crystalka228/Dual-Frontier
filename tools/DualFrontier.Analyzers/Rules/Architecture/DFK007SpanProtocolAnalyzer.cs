using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DualFrontier.Analyzers.Rules.Architecture;

/// <summary>
/// DFK007: reports a class field or property typed <c>SpanLease&lt;T&gt;</c>.
/// A lease is transient; a struct that holds one while it iterates is not reported.
/// </summary>
/// <remarks>
/// K-L7; ANALYZER_RULES section 1.1 (rule registry).
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DFK007SpanProtocolAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "DFK007";

    private static readonly LocalizableString Title =
        "К-L7 Span protocol — Span<T>/ReadOnlySpan<T> contract на storage access";

    private static readonly LocalizableString MessageFormat =
        "Storage access violates Span protocol contract: {0}";

    private static readonly LocalizableString Description =
        "Per К-L7, managed access к native storage flows through Span<T>/ReadOnlySpan<T> " +
        "contracts. Storage may not be copied to managed arrays, exposed via IEnumerable, " +
        "or retained across span lifetimes.";

    private const string Category = "DualFrontier.Architecture";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: Title,
        messageFormat: MessageFormat,
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: Description,
        helpLinkUri: "https://github.com/Crystalka228/Dual-Frontier/blob/main/docs/architecture/ANALYZER_RULES.md#dfk007");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterSymbolAction(AnalyzeMember, SymbolKind.Field, SymbolKind.Property);
    }

    private const string SpanLeaseFqn = "DualFrontier.Core.Interop.SpanLease<T>";

    private static void AnalyzeMember(SymbolAnalysisContext context)
    {
        // A struct enumerator holding a lease lives no longer than the lease.
        if (context.Symbol.ContainingType?.TypeKind != TypeKind.Class)
        {
            return;
        }

        ITypeSymbol? memberType = context.Symbol switch
        {
            IFieldSymbol field => field.Type,
            IPropertySymbol property => property.Type,
            _ => null,
        };

        if (memberType is INamedTypeSymbol named
            && named.OriginalDefinition.ToDisplayString() == SpanLeaseFqn)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                Rule, context.Symbol.Locations[0],
                $"'{context.Symbol.Name}' retains a SpanLease<T> as storage state — spans are transient (К-L7)"));
        }
    }
}
