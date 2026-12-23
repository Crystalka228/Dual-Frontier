using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Threading;
using DualFrontier.Analyzers.Rules.Discipline;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace DualFrontier.Analyzers.Rules.Architecture;

/// <summary>
/// DFK012_B: reports an entry of <c>[SystemAccess]</c> whose type the class never names in a
/// call that touches a component. The entry orders or separates systems that could run side by
/// side. An event is named as such: the attribute takes components.
/// </summary>
/// <remarks>
/// A class marked <c>[BridgeImplementation]</c> or <c>[ReservedStub]</c> is not reported: its
/// declaration stands before its body. An entry in <c>writes</c> that is only read is not
/// reported either: a change through a handle the component holds is a write of the component,
/// and no call shows it. K-L12; ANALYZER_RULES section 1.1 (rule registry).
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DFK012_BUnusedDeclarationAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "DFK012_B";

    private static readonly LocalizableString Title =
        "К-L12 declared access — a [SystemAccess] entry the system never uses";

    private static readonly LocalizableString MessageFormat =
        "System '{0}' declares '{1}' in its [SystemAccess], but {2}: remove the entry";

    private static readonly LocalizableString Description =
        "Per К-L12, the scheduler composes phases from what systems declare. An entry the class " +
        "never uses keeps apart systems that could run in parallel, and a wrong write entry is a " +
        "conflict with the true writer. An event has no place in the attribute.";

    private const string Category = "DualFrontier.Architecture";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: Title,
        messageFormat: MessageFormat,
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: Description,
        helpLinkUri: "https://github.com/Crystalka228/Dual-Frontier/blob/main/docs/architecture/ANALYZER_RULES.md#dfk012_b",
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterCompilationStartAction(static compilationStart =>
        {
            if (SystemAccessAnalysis.For(compilationStart.Compilation) is { } analysis)
            {
                Analyze(compilationStart, analysis);
            }
        });
    }

    private const string BridgeFqn = "DualFrontier.Contracts.Attributes.BridgeImplementationAttribute";
    private const string EventFqn = "DualFrontier.Contracts.Core.IEvent";
    private const string ComponentFqn = "DualFrontier.Contracts.Core.IComponent";

    private static void Analyze(CompilationStartAnalysisContext context, SystemAccessAnalysis analysis)
    {
        var used = new ConcurrentDictionary<INamedTypeSymbol, ConcurrentDictionary<ITypeSymbol, bool>>(
            SymbolEqualityComparer.Default);
        var entries = new ConcurrentBag<(INamedTypeSymbol System, ITypeOfOperation Entry)>();

        context.RegisterOperationAction(
            operation => Collect(
                ((IInvocationOperation)operation.Operation).TargetMethod, operation.ContainingSymbol, operation.CancellationToken),
            OperationKind.Invocation);
        context.RegisterOperationAction(
            operation => Collect(
                ((IMethodReferenceOperation)operation.Operation).Method, operation.ContainingSymbol, operation.CancellationToken),
            OperationKind.MethodReference);
        context.RegisterOperationAction(
            operation => Collect(
                ((IMemberReferenceOperation)operation.Operation).Member, operation.ContainingSymbol, operation.CancellationToken),
            OperationKind.PropertyReference,
            OperationKind.FieldReference,
            OperationKind.EventReference);
        context.RegisterOperationAction(
            operation =>
            {
                if (((IObjectCreationOperation)operation.Operation).Constructor is { } constructor)
                {
                    Collect(constructor, operation.ContainingSymbol, operation.CancellationToken);
                }
            },
            OperationKind.ObjectCreation);
        context.RegisterOperationAction(
            operation =>
            {
                var attribute = (IAttributeOperation)operation.Operation;
                if (operation.ContainingSymbol is not INamedTypeSymbol system
                    || !SymbolEqualityComparer.Default.Equals(attribute.Operation.Type, analysis.Attribute)
                    || HasNoBodyYet(system))
                {
                    return;
                }

                foreach (IOperation descendant in attribute.Descendants())
                {
                    if (descendant is ITypeOfOperation entry && entry.TypeOperand.TypeKind != TypeKind.Error)
                    {
                        entries.Add((system, entry));
                    }
                }
            },
            OperationKind.Attribute);

        // At the end of the compilation, because the end of a class does not wait for its nested types.
        context.RegisterCompilationEndAction(end =>
        {
            foreach ((INamedTypeSymbol system, ITypeOfOperation entry) in entries)
            {
                if (used.TryGetValue(system, out ConcurrentDictionary<ITypeSymbol, bool>? types)
                    && (types.ContainsKey(entry.TypeOperand) || types.ContainsKey(entry.TypeOperand.OriginalDefinition)))
                {
                    continue;
                }

                end.ReportDiagnostic(Diagnostic.Create(
                    Rule,
                    entry.Syntax.GetLocation(),
                    system.Name,
                    entry.TypeOperand.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                    IsOnlyAnEvent(entry.TypeOperand)
                        ? "it is an event and the attribute takes components"
                        : "no call in the class touches it"));
            }
        });

        void Collect(ISymbol member, ISymbol place, CancellationToken cancellation)
        {
            if (analysis.SystemAround(place, cancellation) is not { } system)
            {
                return;
            }

            // A generic method of the class, or a generic type nested in it, may hand its type argument on
            // to a call that touches the component.
            var method = member as IMethodSymbol;
            bool touches = method is not null && analysis.AccessOf(method) != SystemAccessAnalysis.Access.None;
            if (!touches
                && !SymbolEqualityComparer.Default.Equals(analysis.SystemAround(member.OriginalDefinition, cancellation), system))
            {
                return;
            }

            ConcurrentDictionary<ITypeSymbol, bool> types = used.GetOrAdd(
                system, static _ => new ConcurrentDictionary<ITypeSymbol, bool>(SymbolEqualityComparer.Default));
            foreach (ITypeSymbol argument in method?.TypeArguments ?? ImmutableArray<ITypeSymbol>.Empty)
            {
                types.TryAdd(argument, true);

                // Slot<T> stands for every closed Slot that the attribute declares: which one it is, the call
                // does not say.
                if (touches && SystemAccessAnalysis.HoldsTypeParameter(argument, cancellation))
                {
                    types.TryAdd(argument.OriginalDefinition, true);
                }
            }

            foreach (INamedTypeSymbol type in Walk.Chain(member.ContainingType, static type => type.ContainingType, cancellation))
            {
                foreach (ITypeSymbol argument in type.TypeArguments)
                {
                    types.TryAdd(argument, true);
                }
            }
        }
    }

    private static bool HasNoBodyYet(INamedTypeSymbol system)
    {
        if (ReservedStubAnalysis.HasReservedStub(system))
        {
            return true;
        }

        foreach (AttributeData attribute in system.GetAttributes())
        {
            if (attribute.AttributeClass?.ToDisplayString() == BridgeFqn)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsOnlyAnEvent(ITypeSymbol type)
    {
        bool isEvent = false;
        foreach (INamedTypeSymbol implemented in type.AllInterfaces)
        {
            string name = implemented.ToDisplayString();
            if (name == ComponentFqn)
            {
                return false;
            }

            isEvent |= name == EventFqn;
        }

        return isEvent;
    }
}
