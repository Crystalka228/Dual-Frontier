using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace DualFrontier.Analyzers.Rules.NativeBoundary;

/// <summary>
/// DFK001: reports <c>NativeLibrary</c> load and export lookups and
/// <c>Marshal.GetDelegateForFunctionPointer</c> outside the sanctioned interop
/// surface. The native dialect is out of a Roslyn analyzer's reach.
/// </summary>
/// <remarks>
/// K-L1; ANALYZER_RULES section 1.1 (rule registry).
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DFK001NativeLanguageAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "DFK001";

    private static readonly LocalizableString Title =
        "К-L1 native language discipline — managed bridges flow through canonical P/Invoke surface";

    private static readonly LocalizableString MessageFormat =
        "Managed/native boundary violates К-L1 language discipline: {0}";

    private static readonly LocalizableString Description =
        "Per К-L1, native side uses C++23 with canonical P/Invoke binding " +
        "к managed side. Managed code must not bypass canonical surface (e.g., via " +
        "alternate interop libraries, unsanctioned DllImport, or non-canonical native " +
        "symbol bindings).";

    private const string Category = "DualFrontier.NativeBoundary";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: Title,
        messageFormat: MessageFormat,
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: Description,
        helpLinkUri: "https://github.com/Crystalka228/Dual-Frontier/blob/main/docs/architecture/ANALYZER_RULES.md#dfk001");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterOperationAction(AnalyzeInvocation, OperationKind.Invocation);
    }

    private const string MarshalFqn = "System.Runtime.InteropServices.Marshal";
    private const string NativeLibraryFqn = "System.Runtime.InteropServices.NativeLibrary";

    private static void AnalyzeInvocation(OperationAnalysisContext context)
    {
        var invocation = (IInvocationOperation)context.Operation;
        IMethodSymbol target = invocation.TargetMethod;
        string? owner = target.ContainingType?.ToDisplayString();

        bool isDynamicInterop =
            (owner == MarshalFqn && target.Name == "GetDelegateForFunctionPointer")
            || (owner == NativeLibraryFqn
                && (target.Name == "Load" || target.Name == "TryLoad"
                    || target.Name == "GetExport" || target.Name == "TryGetExport"));

        if (!isDynamicInterop
            || SanctionedInteropSurface.IsSanctioned(context.ContainingSymbol?.ContainingNamespace))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Rule, invocation.Syntax.GetLocation(),
            $"'{owner}.{target.Name}' native bridge outside the sanctioned interop surface (К-L1)"));
    }
}
