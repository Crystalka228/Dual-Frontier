using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using DualFrontier.Analyzers.Rules;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace DualFrontier.Analyzers.Tests;

/// <summary>
/// Holds the rules of the analyzer to <see cref="Walk"/>: outside of it no loop follows links, no work
/// list is kept and no method calls itself. Such a loop has no limit, and in the compiler that means a build
/// that hangs or takes all memory.
/// </summary>
public sealed class BoundedWalkMetaTests
{
    private const string Analyzers = "tools/DualFrontier.Analyzers";

    [Fact]
    public void NoRule_WalksOnItsOwn()
        => RepoTree.TrackedCsFiles(Analyzers)
            .Where(file => file != Analyzers + "/Rules/Walk.cs")
            .SelectMany(file => Walks(RepoTree.Read(file)).Select(walk => $"{file}: {walk}"))
            .Should().BeEmpty("a rule follows links through Walk.Chain or Walk.Graph, which end");

    [Theory]
    [InlineData("while (t != null) t = t.Base;", "while")]
    [InlineData("do { t = t.Base; } while (t != null);", "do")]
    [InlineData("for (var b = t; b != null; b = b.Base) { }", "for")]
    [InlineData("for (;;) { }", "for")]
    [InlineData("again: goto again;", "goto")]
    [InlineData("var q = new System.Collections.Generic.Queue<T>();", "Queue")]
    [InlineData("Stack<T> s = new();", "Stack")]
    [InlineData("M(t.Base);", "M calls itself")]
    [InlineData("N(t);", "M calls itself", "N calls itself")]
    [InlineData("L(t); void L(T x) => L(x.Base);", "L calls itself")]
    [InlineData("System.Action<T> f = M;", "M calls itself")]
    public void TheDetector_SeesAWalk(string body, params string[] walks)
        => Walks(Class(body)).Should().BeEquivalentTo(walks);

    [Theory]
    [InlineData("for (int i = 0; i < 3; i++) { }")]
    [InlineData("for (int i = 9; i >= 0; i -= 2) { }")]
    [InlineData("foreach (var x in t.All) { }")]
    [InlineData("K(t); other.M(t);")]
    public void TheDetector_PassesALoopWithAnEnd(string body) => Walks(Class(body)).Should().BeEmpty();

    private static string Class(string body)
        => $"class C {{ void M(T t) {{ {body} }} void N(T t) {{ M(t); }} void K(T t) {{ }} }}";

    private static IEnumerable<string> Walks(string source)
    {
        SyntaxNode root = CSharpSyntaxTree.ParseText(source).GetRoot();
        foreach (SyntaxNode node in root.DescendantNodes())
        {
            switch (node)
            {
                case WhileStatementSyntax: yield return "while"; break;
                case DoStatementSyntax: yield return "do"; break;
                case GotoStatementSyntax: yield return "goto"; break;
                case ForStatementSyntax loop when !Counts(loop): yield return "for"; break;
                case GenericNameSyntax { Identifier.Text: "Queue" or "Stack" or "LinkedList" or "PriorityQueue" } name:
                    yield return name.Identifier.Text;
                    break;
            }
        }

        foreach (string name in CallingThemselves(root))
            yield return $"{name} calls itself";
    }

    // A counting loop has a condition and moves a number; anything else may follow links.
    private static bool Counts(ForStatementSyntax loop)
        => loop.Condition is not null && loop.Incrementors.Count > 0 && loop.Incrementors.All(step =>
            step is PostfixUnaryExpressionSyntax or PrefixUnaryExpressionSyntax
            || step is AssignmentExpressionSyntax assignment && !assignment.IsKind(SyntaxKind.SimpleAssignmentExpression));

    /// <summary>
    /// The methods and local functions of one file that reach themselves, by name and without a receiver.
    /// Overloads share a name; a rule that needs them to call each other gives them two names.
    /// </summary>
    private static IEnumerable<string> CallingThemselves(SyntaxNode root)
    {
        var uses = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (SyntaxNode node in root.DescendantNodes())
        {
            string? name = node switch
            {
                MethodDeclarationSyntax method => method.Identifier.Text,
                LocalFunctionStatementSyntax local => local.Identifier.Text,
                _ => null,
            };
            if (name is null) continue;
            if (!uses.TryGetValue(name, out HashSet<string>? used))
                uses[name] = used = new HashSet<string>(StringComparer.Ordinal);
            used.UnionWith(node.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Where(id => id.Parent is not MemberAccessExpressionSyntax access || access.Expression == id
                             || access.Expression is ThisExpressionSyntax)
                .Select(id => id.Identifier.Text));
        }

        return uses.Keys.Where(name => uses[name]
            .Where(uses.ContainsKey)
            .Any(first => Walk.Graph(
                    first, at => uses[at].Where(uses.ContainsKey), StringComparer.Ordinal, default)
                .Contains(name)));
    }
}
