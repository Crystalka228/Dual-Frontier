using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace DualFrontier.Analyzers.Rules.Architecture;

/// <summary>
/// DFK012_A: reports a call by which a class with <c>[SystemAccess]</c> reads a component it
/// declares in neither list, or writes one it does not declare in <c>writes</c>. The scheduler
/// runs systems side by side by their declarations, so such an access is a data race.
/// </summary>
/// <remarks>
/// It sees the code of the class itself and follows no call into another class or a base
/// class; a call whose component is a type parameter is skipped. K-L12; ANALYZER_RULES
/// section 1.1 (rule registry).
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DFK012_AUndeclaredAccessAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "DFK012_A";

    private static readonly LocalizableString Title =
        "К-L12 declared access — a system touches a component its [SystemAccess] does not declare";

    private static readonly LocalizableString MessageFormat =
        "System '{0}' {1} component '{2}' without declaring it: add typeof({2}) to {3} of its [SystemAccess]";

    private static readonly LocalizableString Description =
        "Per К-L12, the scheduler composes phases from what systems declare, and the systems of one " +
        "phase run in parallel. A component that is read has to stand in reads or writes, a component " +
        "that is written in writes; otherwise two systems can touch it at the same time.";

    private const string Category = "DualFrontier.Architecture";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: Title,
        messageFormat: MessageFormat,
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: Description,
        helpLinkUri: "https://github.com/Crystalka228/Dual-Frontier/blob/main/docs/architecture/ANALYZER_RULES.md#dfk012_a");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterCompilationStartAction(static compilationStart =>
        {
            if (SystemAccessAnalysis.For(compilationStart.Compilation) is not { } analysis)
            {
                return;
            }

            compilationStart.RegisterOperationAction(
                operation => Check(
                    operation, analysis, ((IInvocationOperation)operation.Operation).TargetMethod),
                OperationKind.Invocation);
            compilationStart.RegisterOperationAction(
                operation => Check(
                    operation, analysis, ((IMethodReferenceOperation)operation.Operation).Method),
                OperationKind.MethodReference);
        });
    }

    private static void Check(
        OperationAnalysisContext context, SystemAccessAnalysis analysis, IMethodSymbol method)
    {
        SystemAccessAnalysis.Access access = analysis.AccessOf(method);
        if (access == SystemAccessAnalysis.Access.None
            || method.TypeArguments[0] is not INamedTypeSymbol component
            || component.TypeKind == TypeKind.Error
            || SystemAccessAnalysis.HoldsTypeParameter(component, context.CancellationToken)
            || analysis.SystemAround(context.ContainingSymbol, context.CancellationToken) is not { } system
            || analysis.DeclarationOf(system) is not { } declaration)
        {
            return;
        }

        bool writes = access == SystemAccessAnalysis.Access.Write;
        if (SystemAccessAnalysis.Declares(declaration, "writes", component)
            || (!writes && SystemAccessAnalysis.Declares(declaration, "reads", component)))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Rule,
            context.Operation.Syntax.GetLocation(),
            system.Name,
            writes ? "writes" : "reads",
            component.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
            writes ? "writes" : "reads or writes"));
    }
}
