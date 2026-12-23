using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DualFrontier.Analyzers.Rules.Discipline;

/// <summary>
/// DFL025_A: reports a <c>[Fact]</c> or <c>[Theory]</c> method that refers to a
/// <c>[ReservedStub]</c> type or its members while neither the method nor its
/// class has <c>[Trait("Category", "ReservedStub")]</c>. A reflection-only
/// reference such as <c>typeof</c> is reported too.
/// </summary>
/// <remarks>
/// ANALYZER_RULES section 1.1 (rule registry).
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DFL025_AReservedStubInvocationAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "DFL025_A";

    /// <summary>The attribute is matched by name: this project cannot reference Contracts.</summary>
    public const string ReservedStubAttributeFqn = "DualFrontier.Contracts.Analyzer.ReservedStubAttribute";

    private static readonly LocalizableString Title =
        "DFL025_A — test classes invoking [ReservedStub]-tagged behavior need [Trait(\"Category\", \"ReservedStub\")]";

    private static readonly LocalizableString MessageFormat =
        "Test class '{0}' invokes [ReservedStub]-tagged type '{1}' without [Trait(\"Category\", \"ReservedStub\")]";

    private static readonly LocalizableString Description =
        "A test class that refers to a [ReservedStub]-tagged type or member must carry " +
        "[Trait(\"Category\", \"ReservedStub\")], so that a filter can tell tests of inert surfaces " +
        "apart. A reflection-only reference such as typeof is reported too.";

    private const string Category = "DualFrontier.Discipline";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: Title,
        messageFormat: MessageFormat,
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: Description,
        helpLinkUri: "https://github.com/Crystalka228/Dual-Frontier/blob/main/docs/architecture/ANALYZER_RULES.md#dfl025_a");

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

        if (ReservedStubAnalysis.GetXunitTestAttribute(method) is null
            || ReservedStubAnalysis.HasReservedStubTrait(method))
        {
            return;
        }

        ITypeSymbol? stub = ReservedStubAnalysis.FirstTouchedReservedStub(
            context.SemanticModel, methodDeclaration, context.CancellationToken);
        if (stub is null)
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Rule,
            methodDeclaration.Identifier.GetLocation(),
            method.ContainingType?.Name ?? method.Name,
            stub.Name));
    }
}
