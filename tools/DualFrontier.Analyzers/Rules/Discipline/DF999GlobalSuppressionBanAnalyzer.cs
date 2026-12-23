using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace DualFrontier.Analyzers.Rules.Discipline;

/// <summary>
/// DF999: reports <c>[assembly: SuppressMessage]</c> and any file named
/// <c>GlobalSuppressions.cs</c>; both hide where a violation is. A suppression is
/// lawful only at the site, as a <c>DFK-WAIVER</c>.
/// </summary>
/// <remarks>
/// CODING_STANDARDS section 5.3 (the suppression law); ANALYZER_RULES section 1.1
/// (rule registry).
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DF999GlobalSuppressionBanAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "DF999";

    private static readonly LocalizableString Title =
        "DF999 — solution-wide GlobalSuppressions / [assembly: SuppressMessage] banned";

    private static readonly LocalizableString MessageFormat =
        "Solution-wide suppression violates DF999 self-policing discipline: {0}";

    private static readonly LocalizableString Description =
        "Per Q-L-18 + PA-002 axiom, assembly-level suppression attributes " +
        "([assembly: SuppressMessage]) and GlobalSuppressions.cs files hide " +
        "violation locus. Per-site suppression discipline preserves locus + audit " +
        "trail per Q-L-20 hybrid site-scoped suppression CAPA tracking.";

    private const string Category = "DualFrontier.Discipline";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: Title,
        messageFormat: MessageFormat,
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: Description,
        helpLinkUri: "https://github.com/Crystalka228/Dual-Frontier/blob/main/docs/architecture/ANALYZER_RULES.md#df999");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterSyntaxNodeAction(AnalyzeAssemblyAttribute, SyntaxKind.Attribute);
        context.RegisterSyntaxTreeAction(AnalyzeSyntaxTree);
    }

    private const string SuppressMessageFqn =
        "System.Diagnostics.CodeAnalysis.SuppressMessageAttribute";

    private const string GlobalSuppressionsFileName = "GlobalSuppressions.cs";

    private static void AnalyzeAssemblyAttribute(SyntaxNodeAnalysisContext context)
    {
        var attribute = (AttributeSyntax)context.Node;

        // Only assembly-target attributes.
        if (attribute.Parent is not AttributeListSyntax list
            || list.Target is null
            || !list.Target.Identifier.IsKind(SyntaxKind.AssemblyKeyword))
        {
            return;
        }

        // The tree check already reports a GlobalSuppressions.cs file.
        if (EndsWithFileName(attribute.SyntaxTree.FilePath, GlobalSuppressionsFileName))
        {
            return;
        }

        ISymbol? constructed =
            context.SemanticModel.GetSymbolInfo(attribute, context.CancellationToken).Symbol;
        if ((constructed as IMethodSymbol)?.ContainingType?.ToDisplayString() != SuppressMessageFqn)
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Rule,
            attribute.GetLocation(),
            "[assembly: SuppressMessage] — use a per-site DFK-WAIVER instead"));
    }

    private static void AnalyzeSyntaxTree(SyntaxTreeAnalysisContext context)
    {
        if (!EndsWithFileName(context.Tree.FilePath, GlobalSuppressionsFileName))
        {
            return;
        }

        Location location = Location.Create(context.Tree, new TextSpan(0, 0));
        context.ReportDiagnostic(Diagnostic.Create(
            Rule,
            location,
            "GlobalSuppressions.cs — solution-wide suppression file banned"));
    }

    private static bool EndsWithFileName(string? path, string fileName)
    {
        if (string.IsNullOrEmpty(path) || path!.Length < fileName.Length)
        {
            return false;
        }

        if (!path.EndsWith(fileName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (path.Length == fileName.Length)
        {
            return true;
        }

        char separator = path[path.Length - fileName.Length - 1];
        return separator == '/' || separator == '\\';
    }
}
