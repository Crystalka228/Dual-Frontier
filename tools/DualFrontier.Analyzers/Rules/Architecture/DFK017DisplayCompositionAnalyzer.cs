using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DualFrontier.Analyzers.Rules.Architecture;

/// <summary>
/// DFK017: reports a class that carries <c>[Layer]</c> without deriving from the
/// <c>Layer</c> base. Composition order and cross-layer draws are not analysed.
/// </summary>
/// <remarks>
/// K-L17; ANALYZER_RULES section 1.1 (rule registry).
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DFK017DisplayCompositionAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "DFK017";

    private static readonly LocalizableString Title =
        "К-L17 display composition — multi-layer composition discipline";

    private static readonly LocalizableString MessageFormat =
        "Display composition violates К-L17 multi-layer protocol: {0}";

    private static readonly LocalizableString Description =
        "Per К-L17, display composition is a multi-layer stack with declared composition " +
        "order. Managed renderers respect layer boundaries; cross-layer composition, " +
        "out-of-order draws, or alternate composition surfaces violate К-L17.";

    private const string Category = "DualFrontier.Architecture";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: Title,
        messageFormat: MessageFormat,
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: Description,
        helpLinkUri: "https://github.com/Crystalka228/Dual-Frontier/blob/main/docs/architecture/ANALYZER_RULES.md#dfk017");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterSymbolAction(AnalyzeLayer, SymbolKind.NamedType);
    }

    private const string LayerAttributeFqn = "DualFrontier.Contracts.Display.LayerAttribute";
    private const string LayerBaseFqn = "DualFrontier.Application.Display.Layer";

    private static void AnalyzeLayer(SymbolAnalysisContext context)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (type.TypeKind != TypeKind.Class)
        {
            return;
        }

        bool hasLayerAttribute = false;
        foreach (AttributeData attribute in type.GetAttributes())
        {
            if (attribute.AttributeClass?.ToDisplayString() == LayerAttributeFqn)
            {
                hasLayerAttribute = true;
                break;
            }
        }

        if (!hasLayerAttribute)
        {
            return; // layers register via the Layer base, not [Layer]
        }

        foreach (INamedTypeSymbol baseType in
            Walk.Chain(type.BaseType, static type => type.BaseType, context.CancellationToken))
        {
            if (baseType.ToDisplayString() == LayerBaseFqn)
            {
                return; // proper Layer subclass -> compliant
            }
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Rule, type.Locations[0],
            $"'{type.Name}' carries [Layer(...)] without deriving from the Layer base (К-L17 alternate surface)"));
    }
}
