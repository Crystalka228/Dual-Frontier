using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DualFrontier.Analyzers.Tests;

/// <summary>
/// Finds the fields and properties that hold <see cref="Type"/> objects in a strong container. Such
/// a reference to a type of a mod keeps the mod's collectible load context alive for as long as the
/// container lives.
///
/// <para>
/// A container is anything enumerable, so a class derived from a dictionary and an alias count. It
/// holds types when its element mentions <see cref="Type"/>: a key, a value, an item of a pair or a
/// tuple, or a nested container. A <c>ConditionalWeakTable</c> holds its keys weakly and is judged by
/// its values alone. A type that hides a <see cref="Type"/> behind a member of its own is not seen.
/// </para>
/// </summary>
internal static class StrongTypeContainers
{
    // What ImplicitUsings adds to every project, so that its names resolve here as in the build.
    private const string ImplicitUsings = """
        global using System;
        global using System.Collections.Generic;
        global using System.IO;
        global using System.Linq;
        global using System.Net.Http;
        global using System.Threading;
        global using System.Threading.Tasks;
        """;

    /// <summary>One <c>file: Type.Member</c> for each holding field or property of the sources.</summary>
    public static IReadOnlyList<string> Find(IEnumerable<(string Path, string Source)> sources)
    {
        var parse = new CSharpParseOptions(LanguageVersion.Preview);
        var trees = sources.Select(s => CSharpSyntaxTree.ParseText(s.Source, parse, s.Path)).ToList();

        // Only the framework is referenced: what is looked for is framework collections of a
        // framework type, and a name from elsewhere stays unresolved without harm.
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p).StartsWith("System.", StringComparison.Ordinal))
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create(
            "containers",
            trees.Append(CSharpSyntaxTree.ParseText(ImplicitUsings, parse)),
            references);

        var found = new List<string>();
        foreach (SyntaxTree tree in trees)
        {
            SemanticModel model = compilation.GetSemanticModel(tree);
            foreach (SyntaxNode node in tree.GetRoot().DescendantNodes())
            {
                foreach ((string member, ITypeSymbol type) in Members(model, node))
                {
                    if (Holds(type))
                    {
                        found.Add($"{tree.FilePath}: {member}");
                    }
                }
            }
        }

        return found;
    }

    private static IEnumerable<(string Member, ITypeSymbol Type)> Members(SemanticModel model, SyntaxNode node)
    {
        if (node is FieldDeclarationSyntax field)
        {
            foreach (VariableDeclaratorSyntax variable in field.Declaration.Variables)
            {
                var symbol = (IFieldSymbol)model.GetDeclaredSymbol(variable)!;
                yield return ($"{symbol.ContainingType.Name}.{symbol.Name}", symbol.Type);
            }
        }
        else if (node is PropertyDeclarationSyntax property)
        {
            IPropertySymbol symbol = model.GetDeclaredSymbol(property)!;
            yield return ($"{symbol.ContainingType.Name}.{symbol.Name}", symbol.Type);
        }
        else if (node is TypeDeclarationSyntax { ParameterList: { } parameters } declaration)
        {
            // A positional record parameter is a property, and a primary constructor parameter
            // is kept by the object once a member reads it.
            foreach (ParameterSyntax parameter in parameters.Parameters)
            {
                IParameterSymbol symbol = model.GetDeclaredSymbol(parameter)!;
                yield return ($"{declaration.Identifier.ValueText}.{symbol.Name}", symbol.Type);
            }
        }
    }

    private static bool Holds(ITypeSymbol type)
    {
        if (type is IArrayTypeSymbol array)
        {
            return Mentions(array.ElementType);
        }

        if (type is not INamedTypeSymbol named || named.SpecialType == SpecialType.System_String)
        {
            return false;
        }

        if (named.Name == "ConditionalWeakTable" && named.TypeArguments.Length == 2)
        {
            return Holds(named.TypeArguments[1]);
        }

        INamedTypeSymbol[] enumerations = named.AllInterfaces.Append(named)
            .Where(i => i.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T)
            .ToArray();

        // A wrapper that is no container, such as Lazy<T>, holds what its argument holds.
        return enumerations.Length > 0
            ? enumerations.Any(e => Mentions(e.TypeArguments[0]))
            : named.TypeArguments.Any(Holds);
    }

    private static bool Mentions(ITypeSymbol type)
        => type switch
        {
            IArrayTypeSymbol array => Mentions(array.ElementType),
            INamedTypeSymbol { Name: "Type" } t when t.ContainingNamespace.ToDisplayString() == "System" => true,
            INamedTypeSymbol named => named.TypeArguments.Any(Mentions),
            _ => false,
        };
}
