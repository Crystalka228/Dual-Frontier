using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace DualFrontier.Analyzers.Rules.Architecture;

/// <summary>
/// DFK016: reports a literal 1, 2 or 3 passed explicitly as the <c>depth</c>
/// argument of <c>PipelineSlotInterop.Init</c>. A hardcoded depth elsewhere is not
/// detected.
/// </summary>
/// <remarks>
/// K-L16; ANALYZER_RULES section 1.1 (rule registry).
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DFK016PipelineDepthAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "DFK016";

    private static readonly LocalizableString Title =
        "К-L16 pipeline depth — hardcoded D literal should reference PipelineSlotInterop constants";

    private static readonly LocalizableString MessageFormat =
        "Hardcoded pipeline depth literal '{0}' — reference PipelineSlotInterop.DefaultDepth or .MaxDepth";

    private static readonly LocalizableString Description =
        "Per К-L16, pipeline depth D ∈ {1, 2, 3} is canonical surface exposed via " +
        "PipelineSlotInterop.DefaultDepth (2) and PipelineSlotInterop.MaxDepth (3). " +
        "Managed paths hardcoding literal 1/2/3 для pipeline depth bypass the canonical surface.";

    private const string Category = "DualFrontier.Architecture";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: Title,
        messageFormat: MessageFormat,
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: Description,
        helpLinkUri: "https://github.com/Crystalka228/Dual-Frontier/blob/main/docs/architecture/ANALYZER_RULES.md#dfk016");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterOperationAction(AnalyzeInvocation, OperationKind.Invocation);
    }

    private const string PipelineSlotInteropFqn = "DualFrontier.Core.Interop.PipelineSlotInterop";
    private const string DepthMethodName = "Init";
    private const string DepthParameterName = "depth";

    private static void AnalyzeInvocation(OperationAnalysisContext context)
    {
        var invocation = (IInvocationOperation)context.Operation;
        IMethodSymbol target = invocation.TargetMethod;

        if (target.Name != DepthMethodName
            || target.ContainingType?.ToDisplayString() != PipelineSlotInteropFqn)
        {
            return;
        }

        foreach (IArgumentOperation argument in invocation.Arguments)
        {
            // An omitted optional argument surfaces as a synthesized literal and is the
            // compliant default, so only explicit arguments count.
            if (argument.Parameter?.Name != DepthParameterName
                || argument.ArgumentKind != ArgumentKind.Explicit)
            {
                continue;
            }

            // A literal 1/2/3 (not a named-constant field reference) is the violation.
            if (argument.Value is ILiteralOperation literal
                && literal.ConstantValue.HasValue
                && literal.ConstantValue.Value is int depth
                && depth is 1 or 2 or 3)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    Rule,
                    argument.Value.Syntax.GetLocation(),
                    depth));
            }
        }
    }
}
