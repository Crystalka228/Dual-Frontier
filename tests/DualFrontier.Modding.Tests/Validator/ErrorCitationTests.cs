using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Validator;

/// <summary>
/// An error text sends the author of a mod to a section of MOD_OS_ARCHITECTURE. The sections move
/// and the texts do not, so every citation names the topic of its section too, and here both are held
/// against the headings of the document (CODING_STANDARDS section 6.1, citation form).
/// </summary>
public sealed class ErrorCitationTests
{
    private static readonly Regex StringLiteral = new(
        "\"(?:[^\"\\\\\\r\\n]|\\\\.)*\"", RegexOptions.Compiled);

    // Adjacent literals of one message, so that a citation broken over two lines reads as one.
    private static readonly Regex Concatenation = new(
        "\"\\s*\\+\\s*\\$?\"", RegexOptions.Compiled);

    private static readonly Regex Citation = new(
        @"MOD_OS_ARCHITECTURE section (?<number>\d+(\.\d+)?), (?<topic>[^).:,""]+)", RegexOptions.Compiled);

    private static readonly Regex Heading = new(
        @"^#{2,3} §(?<number>\d+(\.\d+)?) (?<title>.+)$", RegexOptions.Compiled | RegexOptions.Multiline);

    [Fact]
    public void EveryCitationInAnErrorText_NamesASectionThatExists_AndItsTopic()
    {
        Dictionary<string, string> titles = Heading
            .Matches(File.ReadAllText(Path.Combine(
                RepoRoot(), "docs", "architecture", "MOD_OS_ARCHITECTURE.md")).Replace("\r\n", "\n"))
            .ToDictionary(m => m.Groups["number"].Value, m => m.Groups["title"].Value.Replace("`", ""));
        titles.Should().NotBeEmpty("the headings must be found for this to mean anything");

        int citations = 0;
        var wrong = new List<string>();
        foreach ((string file, string literal) in ErrorTexts())
        {
            MatchCollection found = Citation.Matches(literal);
            citations += found.Count;
            wrong.AddRange(found
                .Where(m => !titles.TryGetValue(m.Groups["number"].Value, out string? title)
                    || !title.Contains(m.Groups["topic"].Value.Trim(), StringComparison.OrdinalIgnoreCase))
                .Select(m => $"{file}: {m.Value}"));

            // Any other form escapes the check above.
            if (literal.Contains('§')
                || Regex.Matches(literal, "MOD_OS_ARCHITECTURE").Count != found.Count)
            {
                wrong.Add($"{file}: {literal}");
            }
        }

        citations.Should().BePositive("the error texts must be found for this to mean anything");
        wrong.Should().BeEmpty();
    }

    private static IEnumerable<(string File, string Literal)> ErrorTexts()
    {
        string folder = Path.Combine(RepoRoot(), "src", "DualFrontier.Application", "Modding");
        foreach (string path in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
        {
            string code = string.Join('\n', File.ReadAllLines(path)
                .Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
            foreach (Match literal in StringLiteral.Matches(Concatenation.Replace(code, "")))
                yield return (Path.GetFileName(path), literal.Value);
        }
    }

    private static string RepoRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "DualFrontier.sln")))
            directory = directory.Parent;
        return directory?.FullName
            ?? throw new InvalidOperationException("DualFrontier.sln is in no parent directory");
    }
}
