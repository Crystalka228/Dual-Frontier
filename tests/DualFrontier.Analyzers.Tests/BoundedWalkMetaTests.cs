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
/// list is kept, and within one file no method or property calls itself. Such a loop has no limit, and in the compiler that means a build
/// that hangs or takes all memory. It reads names and shapes and not meaning: it stops the usual forms, and one
/// hidden on purpose, such as a delegate or two files that call each other, is for the review.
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
    [InlineData("this.M(t.Base);", "M calls itself")]
    [InlineData("C.M(t.Base);", "M calls itself")]
    [InlineData("G<int>(t.Base); void G<U>(T x) => G<U>(x.Base);", "G calls itself")]
    [InlineData("for (int i = 0; t != null; i++) t = t.Base;", "for")]
    [InlineData("var l = new List<T> { t }; for (int i = 0; i < l.Count; i++) l.Add(l[i].Base);", "for")]
    [InlineData("var l = new List<T> { t }; for (int i = 0; i < l.Count; i++) l.AddRange(l[i].All);", "for")]
    [InlineData("var q = new ConcurrentQueue<T>();", "ConcurrentQueue")]
    [InlineData("_ = P; } T P { get => P.Base; } void X() {", "P calls itself")]
    public void TheDetector_SeesAWalk(string body, params string[] walks)
        => Walks(Class(body)).Should().BeEquivalentTo(walks);

    [Theory]
    [InlineData("for (int i = 0; i < 3; i++) { }")]
    [InlineData("for (int i = 9; i >= 0; i -= 2) { }")]
    [InlineData("foreach (var x in t.All) { }")]
    [InlineData("K(t); other.M(t);")]
    [InlineData("for (int i = 0, j = 0; i < 3; i++, j += 2) { }")]
    [InlineData("foreach (var x in from) for (int i = 0; i < from.Count; i++) to.Add(x);")]
    [InlineData("} Kind Kind => Kind.A; string Name => t?.Name; bool Is => t is { Is: 1 }; object At => new R(At: 1); void X() {")]
    [InlineData("for (int i = 0; i < a.Length && i < b.Length; i++) { found.Add(a[i]); }")]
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
                case GenericNameSyntax { Identifier.Text: "Queue" or "Stack" or "LinkedList" or "PriorityQueue"
                    or "ConcurrentQueue" or "ConcurrentStack" or "BlockingCollection" } name:
                    yield return name.Identifier.Text;
                    break;
            }
        }

        foreach (string name in CallingThemselves(root))
            yield return $"{name} calls itself";
    }

    // A counting loop moves a number, asks for that number in its condition, and does not add to what the
    // condition measures.
    private static bool Counts(ForStatementSyntax loop)
    {
        if (loop.Condition is null || loop.Incrementors.Count == 0) return false;

        List<string> asked = Names(loop.Condition).ToList();
        bool moves = loop.Incrementors.All(step => step is not AssignmentExpressionSyntax { RawKind: (int)SyntaxKind.SimpleAssignmentExpression })
            && loop.Incrementors.Any(step => step switch
        {
            PostfixUnaryExpressionSyntax up => asked.Contains(up.Operand.ToString()),
            PrefixUnaryExpressionSyntax up => asked.Contains(up.Operand.ToString()),
            AssignmentExpressionSyntax by => asked.Contains(by.Left.ToString()),
            _ => false,
        });
        bool grows = loop.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(call =>
            call.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "Add" or "AddRange" or "Insert" } add
            && asked.Contains(add.Expression.ToString()));
        return moves && !grows;
    }

    private static IEnumerable<string> Names(SyntaxNode node)
        => node.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().Select(name => name.Identifier.Text);

    /// <summary>
    /// The methods, local functions and properties of one file that reach themselves, by name: without a
    /// receiver, through <c>this</c> or through a type of the file.
    /// Overloads share a name; a rule that needs them to call each other gives them two names.
    /// </summary>
    private static IEnumerable<string> CallingThemselves(SyntaxNode root)
    {
        var uses = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        HashSet<string> types = root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>()
            .Select(type => type.Identifier.Text).ToHashSet(StringComparer.Ordinal);
        foreach (SyntaxNode node in root.DescendantNodes())
        {
            string? name = node switch
            {
                MethodDeclarationSyntax method => method.Identifier.Text,
                LocalFunctionStatementSyntax local => local.Identifier.Text,
                PropertyDeclarationSyntax property => property.Identifier.Text,
                _ => null,
            };
            if (name is null) continue;
            if (!uses.TryGetValue(name, out HashSet<string>? used))
                uses[name] = used = new HashSet<string>(StringComparer.Ordinal);
            used.UnionWith(node.DescendantNodes().OfType<SimpleNameSyntax>()
                .Where(id => id.Parent is not (MemberBindingExpressionSyntax or NameColonSyntax or NameEqualsSyntax)
                             && !(node is PropertyDeclarationSyntax { Type: var type }
                                  && (type.Span.Contains(id.Span) || type.ToString() == id.Identifier.Text)))
                .Where(id => id.Parent is not MemberAccessExpressionSyntax access || access.Expression == id
                             || access.Expression is ThisExpressionSyntax || types.Contains(access.Expression.ToString()))
                .Select(id => id.Identifier.Text));
        }

        return uses.Keys.Where(name => uses[name]
            .Where(uses.ContainsKey)
            .Any(first => Walk.Graph(
                    first, at => uses[at].Where(uses.ContainsKey), StringComparer.Ordinal, default)
                .Contains(name)));
    }
}
