using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace DualFrontier.Analyzers.Rules.NativeBoundary;

/// <summary>
/// DFK007_1: reports a call to <c>PipelineSlotInterop.GetSlot</c>, which returns
/// the raw slot pointer, outside <c>DualFrontier.Core.Interop</c>. Managed
/// consumers read through <c>ReadSlotTail</c>.
/// </summary>
/// <remarks>
/// K-L7.1; ANALYZER_RULES section 1.1 (rule registry).
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DFK007_1GpuPipelineSlotAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "DFK007_1";

    private static readonly LocalizableString Title =
        "К-L7.1 GPU pipeline slot — managed access via PipelineSlotInterop.ReadSlotTail";

    private static readonly LocalizableString MessageFormat =
        "GPU pipeline slot access violates К-L7.1: {0}";

    private static readonly LocalizableString Description =
        "Per К-L7.1, managed access к GPU pipeline slot ring flows through " +
        "PipelineSlotInterop.ReadSlotTail API. Direct slot indexing, alternate ring " +
        "buffer surfaces, или raw slot pointer arithmetic violate К-L7.1.";

    private const string Category = "DualFrontier.NativeBoundary";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: Title,
        messageFormat: MessageFormat,
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: Description,
        helpLinkUri: "https://github.com/Crystalka228/Dual-Frontier/blob/main/docs/architecture/ANALYZER_RULES.md#dfk007_1");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterOperationAction(AnalyzeInvocation, OperationKind.Invocation);
    }

    private const string PipelineSlotInteropFqn = "DualFrontier.Core.Interop.PipelineSlotInterop";
    private const string SanctionedNamespace = "DualFrontier.Core.Interop";

    private static void AnalyzeInvocation(OperationAnalysisContext context)
    {
        var invocation = (IInvocationOperation)context.Operation;
        IMethodSymbol target = invocation.TargetMethod;
        if (target.Name != "GetSlot"
            || target.ContainingType?.ToDisplayString() != PipelineSlotInteropFqn)
        {
            return;
        }

        string ns = context.ContainingSymbol?.ContainingNamespace?.ToDisplayString() ?? string.Empty;
        if (ns == SanctionedNamespace
            || ns.StartsWith(SanctionedNamespace + ".", StringComparison.Ordinal))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Rule, invocation.Syntax.GetLocation(),
            "direct PipelineSlotInterop.GetSlot bypasses the sanctioned ReadSlotTail read (К-L7.1)"));
    }
}
