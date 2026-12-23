using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DualFrontier.Analyzers.Rules.Architecture;

/// <summary>
/// DFK003: reports a class that implements <c>IComponent</c> without
/// <c>[ManagedStorage]</c>. A struct component lives in native storage; a class
/// component is held by a managed store and has to say so.
/// </summary>
/// <remarks>
/// K-L3; ANALYZER_RULES section 1.1 (rule registry).
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DFK003StorageOwnershipAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "DFK003";

    private static readonly LocalizableString Title =
        "К-L3 storage ownership — native owns ECS storage; managed accesses via stable spans";

    private static readonly LocalizableString MessageFormat =
        "Managed code violates К-L3 storage ownership invariant: {0}";

    private static readonly LocalizableString Description =
        "Native side owns ECS storage allocation, layout, and lifetime per К-L3. " +
        "Managed code may only access storage через stable spans exposed by Span protocol (К-L7). " +
        "Direct managed allocation of ECS-shaped storage or unsanctioned ownership transfer violates К-L3.";

    private const string Category = "DualFrontier.Architecture";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: Title,
        messageFormat: MessageFormat,
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: Description,
        helpLinkUri: "https://github.com/Crystalka228/Dual-Frontier/blob/main/docs/architecture/ANALYZER_RULES.md#dfk003");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterSymbolAction(AnalyzeComponentType, SymbolKind.NamedType);
    }

    private const string IComponentFqn = "DualFrontier.Contracts.Core.IComponent";
    private const string ManagedStorageFqn = "DualFrontier.Contracts.Modding.ManagedStorageAttribute";

    private static void AnalyzeComponentType(SymbolAnalysisContext context)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (type.TypeKind != TypeKind.Class)
        {
            return;
        }

        bool isComponent = false;
        foreach (INamedTypeSymbol iface in type.AllInterfaces)
        {
            if (iface.ToDisplayString() == IComponentFqn)
            {
                isComponent = true;
                break;
            }
        }

        if (!isComponent)
        {
            return;
        }

        bool hasManagedStorage = false;
        foreach (AttributeData attribute in type.GetAttributes())
        {
            if (attribute.AttributeClass?.ToDisplayString() == ManagedStorageFqn)
            {
                hasManagedStorage = true;
                break;
            }
        }

        if (type.TypeKind == TypeKind.Class && !hasManagedStorage)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                Rule, type.Locations[0],
                $"class component '{type.Name}' must carry [ManagedStorage] (Path β = managed store)"));
        }
    }
}
