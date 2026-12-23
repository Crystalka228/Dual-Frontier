using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace DualFrontier.Analyzers.Rules.Architecture;

/// <summary>
/// What DFK012_A and DFK012_B share: which calls touch a component, whose access such a call
/// is, and what that system declares. Types are looked up by full name, because the analyzer
/// references no assembly of the engine; test fixtures declare types with those names.
/// </summary>
internal sealed class SystemAccessAnalysis
{
    private const string AttributeName = "DualFrontier.Contracts.Attributes.SystemAccessAttribute";
    private const string ContextName = "DualFrontier.Contracts.Sdk.ISystemContext";
    private const string WorldName = "DualFrontier.Core.Interop.NativeWorld";
    private const string SystemBaseName = "DualFrontier.Core.ECS.SystemBase";

    // Null where the compilation does not see the type: a mod may see the context alone.
    private readonly INamedTypeSymbol? _context;
    private readonly INamedTypeSymbol? _world;
    private readonly INamedTypeSymbol? _systemBase;

    private SystemAccessAnalysis(Compilation compilation, INamedTypeSymbol attribute)
    {
        Attribute = attribute;
        _context = compilation.GetTypeByMetadataName(ContextName);
        _world = compilation.GetTypeByMetadataName(WorldName);
        _systemBase = compilation.GetTypeByMetadataName(SystemBaseName);
    }

    /// <summary>How a call touches the component it names.</summary>
    public enum Access
    {
        None,
        Read,
        Write,
    }

    public INamedTypeSymbol Attribute { get; }

    /// <summary>Null when the compilation has no <c>[SystemAccess]</c> to check.</summary>
    public static SystemAccessAnalysis? For(Compilation compilation)
        => compilation.GetTypeByMetadataName(AttributeName) is { } attribute
            ? new SystemAccessAnalysis(compilation, attribute)
            : null;

    /// <summary>The declaration of <paramref name="type"/>, or null.</summary>
    public AttributeData? DeclarationOf(INamedTypeSymbol type)
    {
        foreach (AttributeData attribute in type.GetAttributes())
        {
            if (SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, Attribute))
            {
                return attribute;
            }
        }

        return null;
    }

    /// <summary>
    /// The system that code in <paramref name="symbol"/> belongs to: the innermost enclosing
    /// class with a declaration. A nested type without one works for the class around it.
    /// </summary>
    public INamedTypeSymbol? SystemAround(ISymbol symbol, CancellationToken cancellation)
    {
        INamedTypeSymbol? innermost = symbol as INamedTypeSymbol ?? symbol.ContainingType;
        foreach (INamedTypeSymbol type in Walk.Chain(innermost, static type => type.ContainingType, cancellation))
        {
            if (DeclarationOf(type) is not null)
            {
                return type;
            }
        }

        return null;
    }

    /// <summary>
    /// How a call of <paramref name="method"/> touches the component that is its type argument.
    /// The composites, maps and sets are absent: their type argument is an element, and the
    /// component is the one that holds the handle.
    /// </summary>
    public Access AccessOf(IMethodSymbol method)
    {
        if (method.TypeArguments.Length != 1)
        {
            return Access.None;
        }

        INamedTypeSymbol owner = method.ContainingType;
        if (SymbolEqualityComparer.Default.Equals(owner, _world)
            || SymbolEqualityComparer.Default.Equals(owner, _context))
        {
            switch (method.Name)
            {
                case "TryGetComponent":
                case "GetComponent":
                case "HasComponent":
                case "GetComponents":
                case "GetComponentCount":
                case "AcquireSpan":
                    return Access.Read;
                case "BeginBatch":
                case "AddComponent":
                case "AddComponents":
                case "RemoveComponent":
                    return Access.Write;
            }
        }

        // The managed store reads and writes, and the call does not say which. A read is what
        // it needs at least.
        return SymbolEqualityComparer.Default.Equals(owner, _systemBase) && method.Name == "ManagedStore"
            ? Access.Read
            : Access.None;
    }

    /// <summary>
    /// True for a generic component whose arguments name a type parameter: no attribute can name such a type.
    /// </summary>
    public static bool HoldsTypeParameter(ITypeSymbol component, CancellationToken cancellation)
        => Walk.Graph<ITypeSymbol>(component, PartsOf, SymbolEqualityComparer.Default, cancellation)
            .Any(static part => part.TypeKind == TypeKind.TypeParameter);

    private static IEnumerable<ITypeSymbol> PartsOf(ITypeSymbol type)
    {
        IEnumerable<ITypeSymbol> parts = type switch
        {
            INamedTypeSymbol named => named.TypeArguments,
            IArrayTypeSymbol array => [array.ElementType],
            _ => [],
        };
        return type.ContainingType is { } around ? parts.Append(around) : parts;
    }

    /// <summary>True if the list of <paramref name="parameter"/> holds <paramref name="component"/>.</summary>
    public static bool Declares(AttributeData declaration, string parameter, ITypeSymbol component)
    {
        ImmutableArray<IParameterSymbol> parameters =
            declaration.AttributeConstructor?.Parameters ?? ImmutableArray<IParameterSymbol>.Empty;
        for (int i = 0; i < parameters.Length && i < declaration.ConstructorArguments.Length; i++)
        {
            TypedConstant list = declaration.ConstructorArguments[i];
            if (parameters[i].Name != parameter || list.Kind != TypedConstantKind.Array || list.IsNull)
            {
                continue;
            }

            foreach (TypedConstant entry in list.Values)
            {
                if (SymbolEqualityComparer.Default.Equals(entry.Value as ITypeSymbol, component))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
