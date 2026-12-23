using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DualFrontier.Analyzers.Rules.Discipline;

/// <summary>
/// DFL025_B: reports a <c>[Fact]</c> or <c>[Theory]</c> method with no
/// <c>Skip</c> that refers to a <c>[ReservedStub]</c> type or its members, so a
/// test of an unbuilt module does not pass as evidence. Informational only.
/// </summary>
/// <remarks>
/// ANALYZER_RULES section 1.1 (rule registry).
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DFL025_BStandaloneSkipAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "DFL025_B";

    private static readonly LocalizableString Title =
        "DFL025_B — standalone test methods against reserved-stub modules should use [Fact(Skip=...)]";

    private static readonly LocalizableString MessageFormat =
        "Standalone test '{0}' against reserved-stub module — consider [Fact(Skip=\"<reason>\")]";

    private static readonly LocalizableString Description =
        "Per Lesson #25 refined 3rd extension edge case discipline, standalone test methods " +
        "against modules tagged with [ReservedStub] should declare [Fact(Skip=\"<reason>\")] " +
        "rather than relying on closure-protocol filter exclusion. Suggestion severity — " +
        "informational only.";

    private const string Category = "DualFrontier.Discipline";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: Title,
        messageFormat: MessageFormat,
        category: Category,
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true,
        description: Description,
        helpLinkUri: "https://github.com/Crystalka228/Dual-Frontier/blob/main/docs/architecture/ANALYZER_RULES.md#dfl025_b");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterSyntaxNodeAction(AnalyzeTestMethod, SyntaxKind.MethodDeclaration);
    }

    private static void AnalyzeTestMethod(SyntaxNodeAnalysisContext context)
    {
        var methodDeclaration = (MethodDeclarationSyntax)context.Node;

        if (context.SemanticModel.GetDeclaredSymbol(methodDeclaration, context.CancellationToken)
            is not IMethodSymbol method)
        {
            return;
        }

        AttributeData? test = ReservedStubAnalysis.GetXunitTestAttribute(method);
        if (test is null || ReservedStubAnalysis.HasSkipArgument(test))
        {
            return;
        }

        if (!ReservedStubAnalysis.MethodTouchesReservedStub(
                context.SemanticModel, methodDeclaration, context.CancellationToken))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Rule,
            methodDeclaration.Identifier.GetLocation(),
            method.Name));
    }
}
