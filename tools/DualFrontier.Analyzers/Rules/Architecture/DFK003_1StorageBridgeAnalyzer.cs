using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace DualFrontier.Analyzers.Rules.Architecture;

/// <summary>
/// DFK003_1: reports <c>new ManagedStore&lt;T&gt;(...)</c> outside
/// <c>DualFrontier.Application.Modding</c>, whose per-mod provider owns those
/// stores; a system reads them through <c>SystemBase.ManagedStore&lt;T&gt;()</c>.
/// </summary>
/// <remarks>
/// K-L3.1; ANALYZER_RULES section 1.1 (rule registry).
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DFK003_1StorageBridgeAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "DFK003_1";

    private static readonly LocalizableString Title =
        "К-L3.1 storage bridge — managed bridge facade preserves native ownership";

    private static readonly LocalizableString MessageFormat =
        "Managed bridge surface violates К-L3.1 storage bridge invariant: {0}";

    private static readonly LocalizableString Description =
        "Storage bridge facade binds native-owned storage к managed read surface " +
        "per К-L3.1. Bridge must not allocate, copy, or mutate native storage outside " +
        "the sanctioned span/buffer protocol. Bridge contract preserved across mod load/unload " +
        "lifecycles.";

    private const string Category = "DualFrontier.Architecture";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: Title,
        messageFormat: MessageFormat,
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: Description,
        helpLinkUri: "https://github.com/Crystalka228/Dual-Frontier/blob/main/docs/architecture/ANALYZER_RULES.md#dfk003_1");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterOperationAction(AnalyzeObjectCreation, OperationKind.ObjectCreation);
    }

    private const string ManagedStoreFqn = "DualFrontier.Contracts.Modding.ManagedStore<T>";
    private const string SanctionedProviderNamespace = "DualFrontier.Application.Modding";

    private static void AnalyzeObjectCreation(OperationAnalysisContext context)
    {
        var creation = (IObjectCreationOperation)context.Operation;
        if (creation.Type is not INamedTypeSymbol type
            || type.OriginalDefinition.ToDisplayString() != ManagedStoreFqn)
        {
            return;
        }

        string ns = context.ContainingSymbol?.ContainingNamespace?.ToDisplayString() ?? string.Empty;
        if (ns == SanctionedProviderNamespace
            || ns.StartsWith(SanctionedProviderNamespace + ".", StringComparison.Ordinal))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Rule,
            creation.Syntax.GetLocation(),
            $"direct 'new ManagedStore<T>' bypasses the SystemBase.ManagedStore<T>() API (in '{ns}')"));
    }
}
