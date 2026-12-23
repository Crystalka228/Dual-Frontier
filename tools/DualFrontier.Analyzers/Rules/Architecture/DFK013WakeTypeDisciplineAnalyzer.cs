using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DualFrontier.Analyzers.Rules.Architecture;

/// <summary>
/// DFK013: reports a concrete <c>SystemBase</c> subclass that carries neither
/// <c>[TickRate]</c> nor a <c>[WakeOn*]</c> attribute. What
/// <c>Initialize()</c> does is not inspected. A warning: efficiency, not correctness.
/// </summary>
/// <remarks>
/// K-L13; ANALYZER_RULES section 1.1 (rule registry).
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DFK013WakeTypeDisciplineAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "DFK013";

    private static readonly LocalizableString Title =
        "К-L13 wake type discipline — SystemBase missing [WakeOn*]/[TickRate] defaults к eager Timer";

    private static readonly LocalizableString MessageFormat =
        "System '{0}' missing wake discipline: no [WakeOn*] or [TickRate] annotation";

    private static readonly LocalizableString Description =
        "Per К-L13, systems declare activation explicitly via WakeAttributes. " +
        "A SystemBase subclass without [WakeOnEvent], [WakeOnState], [WakeOnInit], [WakeOnExplicit] " +
        "or [TickRate] runs every tick. A warning: К-L13 is a matter of efficiency, not correctness.";

    private const string Category = "DualFrontier.Architecture";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: Title,
        messageFormat: MessageFormat,
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: Description,
        helpLinkUri: "https://github.com/Crystalka228/Dual-Frontier/blob/main/docs/architecture/ANALYZER_RULES.md#dfk013");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterSymbolAction(AnalyzeSystem, SymbolKind.NamedType);
    }

    private const string SystemBaseFqn = "DualFrontier.Core.ECS.SystemBase";

    private static readonly string[] WakeAttributeFqns =
    {
        "DualFrontier.Contracts.Attributes.TickRateAttribute",
        "DualFrontier.Contracts.Scheduling.WakeOnEventAttribute",
        "DualFrontier.Contracts.Scheduling.WakeOnStateAttribute",
        "DualFrontier.Contracts.Scheduling.WakeOnInitAttribute",
        "DualFrontier.Contracts.Scheduling.WakeOnExplicitAttribute",
        "DualFrontier.Contracts.Scheduling.WakeOnSlotTransitionAttribute",
    };

    private static void AnalyzeSystem(SymbolAnalysisContext context)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (type.TypeKind != TypeKind.Class || type.IsAbstract)
        {
            return;
        }

        bool isSystem = false;
        foreach (INamedTypeSymbol baseType in
            Walk.Chain(type.BaseType, static type => type.BaseType, context.CancellationToken))
        {
            if (baseType.ToDisplayString() == SystemBaseFqn)
            {
                isSystem = true;
                break;
            }
        }

        if (!isSystem)
        {
            return;
        }

        foreach (AttributeData attribute in type.GetAttributes())
        {
            string? fqn = attribute.AttributeClass?.ToDisplayString();
            foreach (string wake in WakeAttributeFqns)
            {
                if (fqn == wake)
                {
                    return; // annotated -> compliant
                }
            }
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Rule, type.Locations[0],
            $"'{type.Name}' : SystemBase lacks [TickRate]/[WakeOn*] activation discipline (К-L13)"));
    }
}
