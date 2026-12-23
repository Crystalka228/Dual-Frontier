using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace DualFrontier.Analyzers.Tests;

/// <summary>
/// The measurable part of the comment law (CODING_STANDARDS section 6.2, never provenance) and of
/// the debt-marker form (section 5.2): what a comment, an XML doc or a
/// <c>[ReservedStub]</c> reason says that only history can explain.
///
/// <para>
/// A family is a regular expression over words. It cannot see a repair narrative or a count, and
/// it cannot tell a step of an algorithm that is called a phase from a phase of the project. Those
/// stay with review.
/// </para>
/// </summary>
internal static class CommentLaw
{
    public const string BareTodo = "bare TODO";

    private static readonly (string Name, Regex Pattern)[] ProvenanceFamilies =
    {
        // Lawful in the two forms of section 5.2: a debt marker and the retirement clause of a
        // waiver.
        ("ledger row", Family(@"(?<!TODO\()(?<!retires with )\bF-\d+\b")),
        ("pull request", Family(@"\bPR\s*#\s*\d+|\b[Pp]ull [Rr]equest\s*#?\s*\d+")),
        ("commit hash", Family(
            @"(?<![\w.#x-])(?=[0-9a-f]*[a-f])(?=[0-9a-f]*[0-9])(?:[0-9a-f]{7,8}|[0-9a-f]{40})(?![\w-])")),
        ("lesson", Family(@"\bLesson\s*#\s*N?\d+|\bLesson\s+#?N?\d+\b")),
        ("decision record", Family(
            @"\b(?:Q-[A-Z]{1,8}-\d+(?:[-.]\d+)*|Q\d+\.[a-z]|S-LOCK-\d+|S\d+-Q\d+(?:\.\d+)?|BD-\d+)\b")),
        ("campaign", Family(
            @"\b(?:STACK_UPDATE|BOUNDARY_W0|LINUX_PRESENT(?:_1)?|DIST_1|UI_1|REV_\d[AB]?|LEDGER_1|"
            + @"CORPUS_CLOSURE\w*|CODEX_CLOSURE|F60A\w*)\b")),
        ("brief", Family(@"\b[A-Z0-9_]+_BRIEF\b|\b[Bb]rief\s*\u00A7")),
        ("phase", Family(@"\bPhase\s+(?:\d+|[\u03B1-\u03B5])")),
        ("milestone", Family(
            @"(?<![\w-])(?:[K\u041A]\d{1,2}(?:\.\d+)*|[K\u041A]-ext(?:-\d+)?|M\d{1,2}(?:\.\d+)+|M\d{1,2}(?=[\s,):;.]|$)"
            + @"|[A\u0410]['\u2019]\.\d+(?:\.[\dx]+)*|V0\.[A-C](?:\.\d+)?|W[1-7](?!\w)|ID[-_][AB]\b|EQ[-_][A-Za-z]\d?\b)")),
    };

    // A method that numbers its own steps as phases tells no history: a numbered label at the start
    // of a comment line, or a phase "of the ... loop". A hit where one of these starts is not counted.
    private static readonly Regex AlgorithmStep = new(
        @"^Phase \d+:|\bPhase \d+ (?:\w+ )?of the \w+ loop\b",
        RegexOptions.CultureInvariant | RegexOptions.Multiline | RegexOptions.Compiled);

    private static readonly Regex UnownedTodo = Family(@"\bTODO\b(?!\(F-\d+\))");

    private static readonly Regex OwnedTodo = Family(@"\bTODO\((F-\d+)\)");

    // What a reason must not name (section 5.1, the reserved-surface attribute).
    private static readonly string[] ReasonFamilies = { "campaign", "lesson", "phase", "milestone" };

    private static readonly Regex ReasonWords = Family(@"\b(?:[Cc]ascade|[Ww]ave|[Mm]ilestone)\b");

    public static IReadOnlyList<string> Families { get; } =
        ProvenanceFamilies.Select(f => f.Name).Append(BareTodo).ToArray();

    /// <summary>Every hit of every family in the comments of one C# source.</summary>
    public static IEnumerable<(string Family, string Match)> CommentHits(string source)
    {
        foreach (string block in CommentBlocks(source))
        {
            HashSet<int> steps = AlgorithmStep.Matches(block).Select(m => m.Index).ToHashSet();

            foreach ((string name, Regex pattern) in ProvenanceFamilies)
            {
                foreach (Match match in pattern.Matches(block))
                {
                    if (name != "phase" || !steps.Contains(match.Index))
                    {
                        yield return (name, match.Value);
                    }
                }
            }

            foreach (Match match in UnownedTodo.Matches(block))
            {
                yield return (BareTodo, match.Value);
            }
        }
    }

    /// <summary>The ledger rows that the debt markers of one C# source name.</summary>
    public static IEnumerable<string> DebtOwners(string source)
        => CommentBlocks(source).SelectMany(block => OwnedTodo.Matches(block).Select(m => m.Groups[1].Value));

    /// <summary>
    /// The <c>[ReservedStub]</c> reasons of one C# source that name a phase, a cascade, a lesson or
    /// a milestone.
    /// </summary>
    public static IEnumerable<string> HistoricStubReasons(string source)
    {
        foreach (AttributeSyntax attribute in Parse(source).DescendantNodes().OfType<AttributeSyntax>())
        {
            string name = attribute.Name.ToString();
            if (!name.EndsWith("ReservedStub", StringComparison.Ordinal)
                && !name.EndsWith("ReservedStubAttribute", StringComparison.Ordinal))
            {
                continue;
            }

            // A long reason is written as a sum of literals; they are read as one text.
            string reason = string.Concat(
                attribute.DescendantNodes().OfType<LiteralExpressionSyntax>()
                    .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                    .Select(l => l.Token.ValueText));

            bool historic = ReasonWords.IsMatch(reason)
                || ProvenanceFamilies.Any(f => ReasonFamilies.Contains(f.Name) && f.Pattern.IsMatch(reason));
            if (historic)
            {
                yield return reason;
            }
        }
    }

    // Comments on adjacent lines are one block, so that a sentence that breaks between a word and
    // its number is still read.
    private static IEnumerable<string> CommentBlocks(string source)
    {
        SyntaxNode root = Parse(source);
        SyntaxTree tree = root.SyntaxTree;
        var block = new StringBuilder();
        int lastLine = -1;

        foreach (SyntaxTrivia trivia in root.DescendantTrivia())
        {
            if (!IsComment(trivia))
            {
                continue;
            }

            FileLinePositionSpan span = tree.GetLineSpan(trivia.FullSpan);
            if (block.Length > 0 && span.StartLinePosition.Line > lastLine + 1)
            {
                yield return block.ToString();
                block.Clear();
            }

            foreach (string line in trivia.ToFullString().Split('\n'))
            {
                string text = line.Trim().TrimStart('/', '*').TrimEnd('/', '*').Trim();
                if (text.Length > 0)
                {
                    block.Append(text).Append('\n');
                }
            }

            // A documentation comment ends behind its last line break.
            LinePosition end = span.EndLinePosition;
            lastLine = end.Character == 0 ? end.Line - 1 : end.Line;
        }

        if (block.Length > 0)
        {
            yield return block.ToString();
        }
    }

    private static bool IsComment(SyntaxTrivia trivia)
        => trivia.IsKind(SyntaxKind.SingleLineCommentTrivia)
            || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)
            || trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
            || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);

    private static SyntaxNode Parse(string source)
        => CSharpSyntaxTree.ParseText(
            source, new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: new[] { "DEBUG" })).GetRoot();

    private static Regex Family(string pattern)
        => new(pattern, RegexOptions.CultureInvariant | RegexOptions.Compiled);
}
