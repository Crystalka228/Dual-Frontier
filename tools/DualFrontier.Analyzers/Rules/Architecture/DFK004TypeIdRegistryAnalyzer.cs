using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DualFrontier.Analyzers.Rules.Architecture;

/// <summary>
/// DFK004: reports a <c>GetHashCode()</c> call on an expression that contains
/// <c>typeof(...)</c>, that is, a type id derived from a hash.
/// A numeric literal id or a second registry is not detected.
/// </summary>
/// <remarks>
/// K-L4; ANALYZER_RULES section 1.1 (rule registry).
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DFK004TypeIdRegistryAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "DFK004";

    private static readonly LocalizableString Title =
        "К-L4 type ID registry — ComponentTypeRegistry SSoT for component identity";

    private static readonly LocalizableString MessageFormat =
        "Component type identity access bypasses ComponentTypeRegistry: {0}";

    private static readonly LocalizableString Description =
        "Per К-L4, ComponentTypeRegistry is the canonical mapping between managed " +
        "component type and native type ID. Direct numeric literal type IDs, alternate " +
        "registry surfaces, or per-system type ID caching outside the registry violate К-L4.";

    private const string Category = "DualFrontier.Architecture";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: Title,
        messageFormat: MessageFormat,
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: Description,
        helpLinkUri: "https://github.com/Crystalka228/Dual-Frontier/blob/main/docs/architecture/ANALYZER_RULES.md#dfk004");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
    }

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;
        if (invocation.Expression is not MemberAccessExpressionSyntax memberAccess
            || memberAccess.Name.Identifier.Text != "GetHashCode")
        {
            return;
        }

        bool derivesFromTypeOf = false;
        foreach (SyntaxNode node in memberAccess.Expression.DescendantNodesAndSelf())
        {
            if (node is TypeOfExpressionSyntax)
            {
                derivesFromTypeOf = true;
                break;
            }
        }

        if (!derivesFromTypeOf)
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Rule, invocation.GetLocation(),
            "hash-derived type id (typeof(...).GetHashCode()) bypasses ComponentTypeRegistry"));
    }
}
