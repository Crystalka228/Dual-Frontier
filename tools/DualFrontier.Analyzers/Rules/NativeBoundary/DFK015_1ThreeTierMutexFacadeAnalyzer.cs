using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace DualFrontier.Analyzers.Rules.NativeBoundary;

/// <summary>
/// DFK015_1: reports <c>new Mutex</c> and <c>new Semaphore</c> anywhere in an
/// analysed project. Locks on native-owned resources and other locking types are
/// not detected.
/// </summary>
/// <remarks>
/// K-L15.1; ANALYZER_RULES section 1.1 (rule registry).
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DFK015_1ThreeTierMutexFacadeAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "DFK015_1";

    private static readonly LocalizableString Title =
        "К-L15.1 three-tier mutex managed facade — concurrency surface respects layer hierarchy";

    private static readonly LocalizableString MessageFormat =
        "Managed concurrency facade violates К-L15.1 three-tier discipline: {0}";

    private static readonly LocalizableString Description =
        "Per К-L15.1, three-tier mutex hierarchy: Layer 1 native compile-time " +
        "isolation + Layer 2 native runtime + Layer 3 managed facade. Managed code " +
        "must use Layer 3 facade APIs only; raw lock/Monitor против native-owned " +
        "resources или alternate locking surfaces violate К-L15.1.";

    private const string Category = "DualFrontier.NativeBoundary";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: Title,
        messageFormat: MessageFormat,
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: Description,
        helpLinkUri: "https://github.com/Crystalka228/Dual-Frontier/blob/main/docs/architecture/ANALYZER_RULES.md#dfk015_1");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterOperationAction(AnalyzeObjectCreation, OperationKind.ObjectCreation);
    }

    private static readonly string[] NativeOwnedSyncFqns =
    {
        "System.Threading.Mutex",
        "System.Threading.Semaphore",
    };

    private static void AnalyzeObjectCreation(OperationAnalysisContext context)
    {
        var creation = (IObjectCreationOperation)context.Operation;
        string? typeFqn = creation.Type?.ToDisplayString();

        foreach (string sync in NativeOwnedSyncFqns)
        {
            if (typeFqn == sync)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    Rule, creation.Syntax.GetLocation(),
                    $"raw '{typeFqn}' bypasses the three-tier mutex facade (К-L15.1)"));
                return;
            }
        }
    }
}
