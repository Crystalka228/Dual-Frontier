using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DualFrontier.Analyzers.Rules.NativeBoundary;

/// <summary>
/// DFK019_A: reports a <c>using</c> directive rooted at another graphics API.
/// Vulkan version constants, vendor extensions, fully qualified names and the
/// hardware itself are not checked.
/// </summary>
/// <remarks>
/// K-L19; ANALYZER_RULES section 1.1 (rule registry).
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DFK019_AStaticVulkanApiAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "DFK019_A";

    private static readonly LocalizableString Title =
        "К-L19 static Vulkan API surface — Vulkan 1.3 baseline + async compute";

    private static readonly LocalizableString MessageFormat =
        "Managed code references Vulkan API surface incompatible with К-L19 baseline: {0}";

    private static readonly LocalizableString Description =
        "Per К-L19, GPU baseline = Vulkan 1.3 + async compute (single tier at " +
        "current cascade). Managed code referencing Vulkan API versions older than 1.3, " +
        "vendor-specific extensions outside Vulkan core, или alternate graphics APIs " +
        "violate К-L19. Hardware-tier runtime capability check deferred к " +
        "DFK019.B (hardware tier expansion cascade).";

    private const string Category = "DualFrontier.NativeBoundary";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: Title,
        messageFormat: MessageFormat,
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: Description,
        helpLinkUri: "https://github.com/Crystalka228/Dual-Frontier/blob/main/docs/architecture/ANALYZER_RULES.md#dfk019_a");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterSyntaxNodeAction(AnalyzeUsingDirective, SyntaxKind.UsingDirective);
    }

    private static readonly string[] AlternateGraphicsRoots =
    {
        "OpenGL", "OpenTK", "DirectX", "Direct3D", "SharpDX", "Vortice", "Metal",
    };

    private static void AnalyzeUsingDirective(SyntaxNodeAnalysisContext context)
    {
        var directive = (UsingDirectiveSyntax)context.Node;
        if (directive.Name is null)
        {
            return;
        }

        string root = directive.Name.ToString();
        int dot = root.IndexOf('.');
        if (dot >= 0)
        {
            root = root.Substring(0, dot);
        }

        foreach (string alternate in AlternateGraphicsRoots)
        {
            if (root == alternate)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    Rule,
                    directive.GetLocation(),
                    $"alternate graphics API '{root}' — Vulkan 1.3 is the sole sanctioned substrate (К-L19)"));
                return;
            }
        }
    }
}
