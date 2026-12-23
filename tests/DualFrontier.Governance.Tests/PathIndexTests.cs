using DualFrontier.Governance;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Governance.Tests;

/// <summary>Which files a text names, and what of a root counts as its tree.</summary>
public sealed class PathIndexTests
{
    private static readonly PathIndex Index = new(new[]
    {
        "README.md", "src/A/Twin.cs", "src/B/Twin.cs", "src/B/Only.cs", "src/B/README.md", "docs/B/Only.cs",
    });

    [Theory]
    [InlineData("src/B/Only.cs", "", "src/B/Only.cs")]
    [InlineData("B/Twin.cs", "", "src/B/Twin.cs")]
    [InlineData("./Only.cs", "src/B", "src/B/Only.cs")]
    [InlineData("../A/Twin.cs", "src/B", "src/A/Twin.cs")]
    [InlineData("A/Twin.cs", "src", "src/A/Twin.cs")]
    [InlineData("/README.md", "src/B", "README.md")]
    public void Resolve_One(string text, string from, string file)
    {
        PathResolution named = Index.Resolve(text, from);

        named.Match.Should().Be(PathMatch.One);
        named.Files.Should().Equal(file);
    }

    [Theory]
    [InlineData("Twin.cs", "src/A", "src/A/Twin.cs", "src/B/Twin.cs")]
    [InlineData("README.md", "", "README.md", "src/B/README.md")]
    [InlineData("B/Only.cs", "", "docs/B/Only.cs", "src/B/Only.cs")]
    public void Resolve_Several(string text, string from, string first, string second)
    {
        PathResolution named = Index.Resolve(text, from);

        named.Match.Should().Be(PathMatch.Several);
        named.Files.Should().Equal(first, second);
    }

    [Theory]
    [InlineData("Gone.cs")]
    [InlineData("twin.cs")]
    [InlineData("win.cs")]
    [InlineData("C/Twin.cs")]
    [InlineData("/Twin.cs")]
    [InlineData("./Twin.cs")]
    [InlineData("../../Twin.cs")]
    [InlineData("../README.md")]
    public void Resolve_None(string text)
    {
        Index.Resolve(text).Match.Should().Be(PathMatch.None);
    }

    [Fact]
    public void Directory_ExistsWhenItHoldsAFile()
    {
        Index.ContainsDirectory("src").Should().BeTrue();
        Index.ContainsDirectory("src/B").Should().BeTrue();
        Index.ContainsDirectory("src/C").Should().BeFalse();
        Index.ContainsFile("src").Should().BeFalse();
    }

    [Fact]
    public void Walk_LeavesOutBuildOutputs_IgnoredDirectories_AndExcludedSubtrees()
    {
        using var root = new TempRoot();
        root.Write(".gitignore", "# dist/kept/\n/dist/\nTestResults/\nnative/build/\n*.zip\n");
        root.Write("tools/governance/SCOPE_EXCLUSIONS.yaml",
            "excluded_paths:\n  - pattern: \".claude/**\"\n  - pattern: \"**/LICENSE.txt\"\n");
        string[] outside =
        {
            "bin/a.cs", "src/obj/a.cs", ".git/config", "dist/a.cs", "TestResults/a.cs", "src/TestResults/a.cs",
            "native/build/a.cs", ".claude/worktrees/x/a.cs",
        };
        string[] inside = { "src/a.cs", "src/dist/a.cs", "src/native/build/a.cs", "native/a.cs", "lib/LICENSE.txt", ".github/w.yml" };
        foreach (string file in outside.Concat(inside))
        {
            root.Write(file, "x\n");
        }

        PathIndex index = PathIndex.Walk(root.Path);

        inside.Should().OnlyContain(f => index.ContainsFile(f));
        outside.Should().OnlyContain(f => !index.ContainsFile(f));
    }

    /// <summary>One link back to the root repeats the whole tree at each level; two of them never end.</summary>
    [Fact]
    public void NoWalk_EntersALinkToADirectory()
    {
        using var root = new TempRoot();
        root.Write("tools/governance/SCOPE_EXCLUSIONS.yaml", "excluded_paths: []\n");
        root.Write("docs/a.md", "x\n");
        System.IO.Directory.CreateSymbolicLink(System.IO.Path.Combine(root.Path, "docs", "loop"), "..");

        CorpusWalker.MarkdownRelPaths(root.Path).Should().Equal("docs/a.md");
        PathIndex.Walk(root.Path).ContainsFile("docs/loop/docs/a.md").Should().BeFalse();
    }
}
