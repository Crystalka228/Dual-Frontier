using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace DualFrontier.Analyzers.Rules.NativeBoundary;

/// <summary>
/// DFK022: reports <c>new EntityId(...)</c> whose <c>Version</c> argument is a
/// compile-time constant. Only the world knows a slot's generation, and a wrong
/// version reads as a dead entity without any error.
/// </summary>
/// <remarks>
/// Exempt: <c>DualFrontier.Core.Interop</c>, which assembles ids from the ABI, and
/// namespaces containing <c>Test</c>. <c>EntityId.Invalid</c> and
/// <c>default</c> invoke no constructor. K-L22; ANALYZER_RULES section 1.1 (rule
/// registry).
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DFK022EntityIdentityAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "DFK022";

    private static readonly LocalizableString Title =
        "К-L22 entity identity — do not construct an EntityId with a fabricated Version";

    private static readonly LocalizableString MessageFormat =
        "Fabricated entity version: 'new EntityId(..., {0})' invents a generation the world " +
        "did not hand back — read it from the world (e.g. lease.Versions[index])";

    private static readonly LocalizableString Description =
        "Per К-L22, span and batch surfaces carry true entity versions and managed code must " +
        "not construct an EntityId whose Version it did not receive from the world. A literal " +
        "version matches only a slot whose generation happens to equal it, so generation " +
        "validation collapses to index-freshness and stale ids stop being detectable. " +
        "EntityId.Invalid and default(EntityId) remain legal; DualFrontier.Core.Interop " +
        "internals and test namespaces are exempt.";

    private const string Category = "DualFrontier.NativeBoundary";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: Title,
        messageFormat: MessageFormat,
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: Description,
        helpLinkUri: "https://github.com/Crystalka228/Dual-Frontier/blob/main/docs/architecture/ANALYZER_RULES.md#dfk022");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterCompilationStartAction(static compilationStart =>
        {
            // Matched by symbol, so an unrelated EntityId elsewhere is not reported.
            INamedTypeSymbol? entityId =
                compilationStart.Compilation.GetTypeByMetadataName(EntityIdMetadataName);
            if (entityId is null)
            {
                return;
            }

            compilationStart.RegisterOperationAction(
                operationContext => AnalyzeObjectCreation(operationContext, entityId),
                OperationKind.ObjectCreation);
        });
    }

    private const string EntityIdMetadataName = "DualFrontier.Contracts.Core.EntityId";
    private const string VersionParameterName = "Version";
    private const string InteropRoot = "DualFrontier.Core.Interop";

    private static void AnalyzeObjectCreation(OperationAnalysisContext context,
                                              INamedTypeSymbol entityId)
    {
        var creation = (IObjectCreationOperation)context.Operation;
        if (!SymbolEqualityComparer.Default.Equals(creation.Type, entityId))
        {
            return;
        }

        string declaringNamespace =
            context.ContainingSymbol?.ContainingNamespace?.ToDisplayString() ?? string.Empty;

        if (declaringNamespace == InteropRoot
            || declaringNamespace.StartsWith(InteropRoot + ".", StringComparison.Ordinal)
            || declaringNamespace.Contains("Test"))
        {
            return;
        }

        foreach (IArgumentOperation argument in creation.Arguments)
        {
            // By parameter name, so a reordered named argument is still found.
            if (argument.Parameter?.Name != VersionParameterName)
            {
                continue;
            }

            // The constant value, not the operation kind: a negated literal, a named
            // const and a widened literal are fabrications too.
            if (argument.Value.ConstantValue.HasValue
                && argument.Value.ConstantValue.Value is int version)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    Rule,
                    argument.Value.Syntax.GetLocation(),
                    version));
            }
        }
    }
}
