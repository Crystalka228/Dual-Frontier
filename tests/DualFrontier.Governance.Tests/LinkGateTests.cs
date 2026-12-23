using DualFrontier.Governance;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Governance.Tests;

/// <summary>
/// G-LINK over small trees on disk, read through the corpus walk: relative links,
/// section targets and line anchors, what is only watched, and what is not read.
/// </summary>
public sealed class LinkGateTests
{
    private const string Doc = "docs/guide/DOC.md";

    private static string Front(string lifecycle = "Live") =>
        $"---\nregister_id: DOC-A-X\nlifecycle: {lifecycle}\nnote: see frontmatter_only.cs:9\n---\n";

    // Code/Ten.cs holds ten lines; the two Twin.cs make a name that fits two files.
    private static TempRoot Tree(string body, string lifecycle = "Live", string path = Doc)
    {
        var root = new TempRoot();
        root.Write("src/Code/Ten.cs", string.Concat(Enumerable.Repeat("x\n", 10)));
        root.Write("src/Code/Open.cs", "x\ny");
        root.Write("src/A/Twin.cs", "x\n");
        root.Write("src/B/Twin.cs", "x\n");
        root.Write("docs/guide/OTHER.md", Front() + "# Top\n\n## One thing\n\n## One thing\n\nUnderlined\n----------\n\n<a id=\"by-hand\"></a>\n");
        root.Write(path, Front(lifecycle) + body);
        return root;
    }

    private static IReadOnlyList<Finding> Check(string body, string lifecycle = "Live", string path = Doc)
    {
        using TempRoot root = Tree(body, lifecycle, path);
        return LinkGate.Validate(root.Path, RegisterSync.LoadCorpus(root.Path).Docs.Where(d => d.RelPath == path).ToList());
    }

    // --- relative links ---

    [Theory]
    [InlineData("[a](OTHER.md)")]
    [InlineData("[a](./OTHER.md) and [b](../../src/Code/Ten.cs)")]
    [InlineData("[a](/src/Code/Ten.cs)")]
    [InlineData("[a](../../src/Code) and [b](/src/A/)")]
    [InlineData("[a](<OTHER.md> \"a title\")")]
    [InlineData("[a](OTHER%2Emd)")]
    [InlineData("[a](https://example.org/gone.md) [b](http://x/y) [c](mailto:a@b.c) ![d](https://example.org/badge.svg)")]
    [InlineData("[![badge](https://example.org/b.svg)](OTHER.md)")]
    [InlineData("[ref]: OTHER.md")]
    [InlineData("[a](OTHER.md (a title))")]
    [InlineData("[a](ftp://x/y) [b](tel:5551) [c](vscode:extension/x) [d](git+ssh:x)")]
    [InlineData("A code span holds no link: `[a](gone.md)`, nor does ``a ` [b](gone.md)``.")]
    public void Link_Green(string body)
    {
        Check(body).Should().BeEmpty();
    }

    [Theory]
    [InlineData("[a](gone.md)", "gone.md")]
    [InlineData("[a](/guide/OTHER.md)", "/guide/OTHER.md")]
    [InlineData("[a](../../../outside.md)", "../../../outside.md")]
    [InlineData("![picture](gone.png)", "gone.png")]
    [InlineData("[![badge](https://example.org/b.svg)](gone.md)", "gone.md")]
    [InlineData("[a](<gone file.md>)", "gone file.md")]
    [InlineData("[ref]: gone.md", "gone.md")]
    [InlineData("[one]: OTHER.md\n[two]: gone.md", "gone.md", 7)]
    [InlineData("[a](gone.md (a title))", "gone.md")]
    [InlineData("[a](../../src/Code/Ten.cs:3)", "../../src/Code/Ten.cs:3")]
    [InlineData("| [a](gone.md) | b |", "gone.md")]
    [InlineData("## A heading with [a](gone.md)", "gone.md")]
    [InlineData("An open backtick ` before [a](gone.md)", "gone.md")]
    [InlineData("[a](Gone.cs:1)", "Gone.cs:1")]
    [InlineData("[a](../../../docs/guide/OTHER.md)", "../../../docs/guide/OTHER.md")]
    public void Link_Red(string body, string target, int line = 6)
    {
        Finding finding = Check(body).Should().ContainSingle().Subject;

        finding.Gate.Should().Be("G-LINK");
        finding.Severity.Should().Be(Severity.Report);
        finding.Subject.Should().Be($"{Doc}:{line}");
        finding.Message.Should().Contain($"'{target}'");
    }

    [Fact]
    public void Link_Red_NamesTheLineOfTheDestination_WhenTheTextRunsOver()
    {
        Check("First line.\n\nA link whose [text runs\nover](gone.md) two lines.\n")
            .Should().ContainSingle().Which.Subject.Should().Be($"{Doc}:9");
    }

    [Fact]
    public void Link_Red_ADirectoryThatHoldsNoFile()
    {
        using TempRoot root = Tree("[a](empty)\n");
        Directory.CreateDirectory(Path.Combine(root.Path, "docs", "guide", "empty"));

        LinkGate.Validate(root.Path, RegisterSync.LoadCorpus(root.Path).Docs.Where(d => d.RelPath == Doc).ToList())
            .Should().ContainSingle();
    }

    // --- section targets ---

    [Theory]
    [InlineData("[a](OTHER.md#top) [b](OTHER.md#one-thing) [c](OTHER.md#one-thing-1)")]
    [InlineData("[a](OTHER.md#underlined) [b](OTHER.md#by-hand) [c](OTHER.md?plain=1#top)")]
    [InlineData("[a](#here)\n\n## Here")]
    [InlineData("[a](#%D0%BC%D0%BE%D1%81%D1%82)\n\n## \u041c\u043e\u0441\u0442")]
    [InlineData("[a](../../src/Code/Ten.cs#no-headings-there)")]
    [InlineData("[a](#title)\n\n## Title ##")]
    public void Section_Green(string body)
    {
        Check(body).Should().BeEmpty();
    }

    [Theory]
    [InlineData("[a](OTHER.md#two-things)", "#two-things")]
    [InlineData("[a](OTHER.md#one-thing-2)", "#one-thing-2")]
    [InlineData("[a](OTHER.md#Top)", "#Top")]
    [InlineData("[a](#here)", "#here")]
    [InlineData("[a](#here)\n\n```\n## Here\n```", "#here")]
    public void Section_Red(string body, string fragment)
    {
        Finding finding = Check(body).Should().ContainSingle().Subject;

        finding.Severity.Should().Be(Severity.Report);
        finding.Subject.Should().Be($"{Doc}:6");
        finding.Message.Should().Contain(fragment);
    }

    // --- line anchors ---

    [Theory]
    [InlineData("`src/Code/Ten.cs:10` and Ten.cs:1 and `Code/Ten.cs:1-10`")]
    [InlineData("../../src/Code/Ten.cs:10, `Ten.cs`:3, `Ten.cs:2,4,6-8`, `Ten.cs:2\u20139`")]
    [InlineData("`Open.cs:2`, a file whose last line has no end")]
    [InlineData("**Ten.cs:5** and see OTHER.md:4")]
    [InlineData("[the other](OTHER.md):4")]
    [InlineData("A shape, not a name: `*.cs:99`, `<Name>.cs:99`, `{x}.cs:99`, `*Tests.cs:99`, `**/Ten.cs:99`")]
    [InlineData("`https://example.org/a/Ten.cs:99` and [x](https://example.org/Ten.cs:99)")]
    [InlineData("Not an anchor: Ten.cs: 99, Ten.cs, line 99, Ten.py:99")]
    public void Anchor_Green(string body)
    {
        Check(body).Should().BeEmpty();
    }

    [Theory]
    [InlineData("`src/Code/Ten.cs:11`", "src/Code/Ten.cs:11", "src/Code/Ten.cs has 10 lines")]
    [InlineData("Ten.cs:9-11", "Ten.cs:9-11", "has 10 lines")]
    [InlineData("Ten.cs:2,11,3", "Ten.cs:2,11,3", "has 10 lines")]
    [InlineData("Ten.cs:0", "Ten.cs:0", "has 10 lines")]
    [InlineData("Ten.cs:99999999999999", "Ten.cs:99999999999999", "has 10 lines")]
    [InlineData("`Open.cs:3`", "Open.cs:3", "has 2 lines")]
    [InlineData("**Ten.cs:11**", "Ten.cs:11", "has 10 lines")]
    [InlineData("`Ten.cs`:11", "Ten.cs`:11", "has 10 lines")]
    [InlineData("[the other](OTHER.md):99", "OTHER.md:99", "docs/guide/OTHER.md has")]
    [InlineData("`Gone.cs:1`", "Gone.cs:1", "is no file of the tree")]
    [InlineData("**Gone.cs:1**", "Gone.cs:1", "is no file of the tree")]
    [InlineData("`.cs:1`", ".cs:1", "is no file of the tree")]
    [InlineData("`src/C/Ten.cs:1`", "src/C/Ten.cs:1", "is no file of the tree")]
    [InlineData("`../Code/Ten.cs:1`", "../Code/Ten.cs:1", "is no file of the tree")]
    public void Anchor_Red(string body, string anchor, string says)
    {
        Finding finding = Check(body).Should().ContainSingle().Subject;

        finding.Severity.Should().Be(Severity.Report);
        finding.Subject.Should().Be($"{Doc}:6");
        finding.Message.Should().Contain(anchor).And.Contain(says);
    }

    [Theory]
    [InlineData("Twin.cs:1")]
    [InlineData("Twin.cs:999")]
    public void Anchor_Monitor_WhenSeveralFilesBearTheName(string body)
    {
        Finding finding = Check(body).Should().ContainSingle().Subject;

        finding.Severity.Should().Be(Severity.Monitor);
        finding.Message.Should().Contain("fits 2 files").And.Contain("src/A/Twin.cs").And.Contain("src/B/Twin.cs");
    }

    // --- the closed rows of the ledger ---

    [Fact]
    public void ClosedRows_Monitor_EveryCheck()
    {
        IReadOnlyList<Finding> findings = Check(
            "| F-1 | [a](gone.md) [b](guide/OTHER.md#gone) `Ten.cs:11` `Gone.cs:1` |\n",
            path: "docs/LEDGER_ARCHIVE.md");

        findings.Should().HaveCount(4);
        findings.Should().OnlyContain(f => f.Severity == Severity.Monitor);
    }

    // --- what is not read ---

    private const string Broken = "[a](gone.md) `Gone.cs:1`";

    [Theory]
    [InlineData("EXECUTED")]
    [InlineData("SUPERSEDED")]
    [InlineData("DEPRECATED")]
    public void NotRead_ADocumentWithATerminalLifecycle(string lifecycle)
    {
        Check(Broken, lifecycle).Should().BeEmpty();
    }

    [Theory]
    [InlineData("Draft")]
    [InlineData("LOCKED")]
    [InlineData("AUTHORED")]
    [InlineData("STALE")]
    public void Read_ADocumentWithAnyOtherLifecycle(string lifecycle)
    {
        Check(Broken, lifecycle).Should().HaveCount(2);
    }

    [Fact]
    public void NotRead_ADocumentUnderHistorical()
    {
        Check(Broken, path: "docs/guide/historical/DOC.md").Should().BeEmpty();
        Check(Broken, path: "docs/guide/historical.md").Should().HaveCount(2);
    }

    [Theory]
    [InlineData("```\n" + Broken + "\n```")]
    [InlineData("~~~text\n" + Broken + "\n~~~")]
    [InlineData("````\n```\n" + Broken + "\n```\n````")]
    [InlineData("```\n```text\n" + Broken + "\n```")]
    [InlineData("- item\n\n  ```\n  " + Broken + "\n  ```")]
    [InlineData("> ```\n> " + Broken + "\n> ```")]
    [InlineData("Text.\n\n    " + Broken + "\n\n    " + Broken)]
    public void NotRead_Code(string body)
    {
        Check(body).Should().BeEmpty();
    }

    [Theory]
    [InlineData("```\ncode\n```\n" + Broken)]
    [InlineData("```a span, not a fence``` " + Broken)]
    [InlineData("- item\n\n    " + Broken)]
    [InlineData("A paragraph\n    " + Broken)]
    public void Read_WhatOnlyLooksLikeCode(string body)
    {
        Check(body).Should().HaveCount(2);
    }

    [Theory]
    [InlineData("## Change history\n\n| V | Change |\n|---|---|\n| 1 | " + Broken + " |")]
    [InlineData("## 10. Change history\n\n" + Broken)]
    [InlineData("### \u00a79.2 \u2014 Change history\n\n" + Broken + "\n\n#### Older\n\n" + Broken)]
    [InlineData("### Version history\n\n- " + Broken)]
    [InlineData("**Version history:**\n\n- v1 " + Broken + "\n  " + Broken + "\n- v2 " + Broken)]
    [InlineData("## 12. Amendment and change history\n\n| V | Change |\n|---|---|\n| 1 | " + Broken + " |")]
    public void NotRead_AChangeHistory(string body)
    {
        Check(body).Should().BeEmpty();
    }

    [Theory]
    [InlineData("## Change history\n\n- row\n\n## After\n\n" + Broken)]
    [InlineData("### Change history\n\n- row\n\n## A higher heading\n\n" + Broken)]
    [InlineData("**Version history:**\n\n- v1\n\n" + Broken)]
    [InlineData("## History\n\n- " + Broken)]
    [InlineData("## 4.1 8-day commit history\n\n" + Broken)]
    [InlineData("## Amendment and change history\n\n" + Broken + "\n\n| V |\n|---|\n| 1 |")]
    [InlineData("## Amendment and change history\n\n| V |\n|---|\n\n## Law\n\n| " + Broken + " |")]
    [InlineData("| Change history |\n|---|\n| " + Broken + " |")]
    public void Read_OutsideTheHistory(string body)
    {
        Check(body).Should().HaveCount(2);
    }

    [Fact]
    public void Section_Green_AHeadingInsideAHistoryIsStillATarget()
    {
        Check("[a](#change-history) [b](#v2)\n\n## Change history\n\n### v2\n").Should().BeEmpty();
    }

    [Fact]
    public void NotRead_TheFrontmatterAReadmeCarriesAtItsEnd()
    {
        using var root = new TempRoot();
        root.Write("docs/README.md", "# Guide\n\n[a](#guide)\n\n---\nregister_id: DOC-G-X\nlifecycle: Live\nnote: Gone.cs:1\n---\n");

        LinkGate.Validate(root.Path, RegisterSync.LoadCorpus(root.Path).Docs).Should().BeEmpty();
    }

    // --- the gate inside the tool ---

    [Theory]
    [InlineData(Broken, true, 1)]
    [InlineData(Broken, false, 0)]
    [InlineData("[a](OTHER.md)", true, 0)]
    public void Validate_RunsTheGate(string body, bool armed, int exit)
    {
        using var root = new TempRoot();
        root.Write("docs/guide/OTHER.md", Enrolled("DOC-A-OTHER") + "# Other\n");
        root.Write(Doc, Enrolled("DOC-A-DOC") + body + "\n");
        var output = new StringWriter();

        RegisterSync.Validate(root.Path, armed, output).Should().Be(exit);
        if (body == Broken)
        {
            output.ToString().Should().Contain($"[G-LINK] {Doc}:14: link 'gone.md'");
        }
    }

    /// <summary>
    /// Text that makes a careless search read the rest of the line again from every sign. Each document takes
    /// a fraction of a second; the bound is far above that and far below what the square of the length costs.
    /// </summary>
    [Theory]
    [InlineData("[a](")]
    [InlineData("[a](<")]
    [InlineData("[a](x \"")]
    [InlineData("![[")]
    [InlineData("`a``b")]
    [InlineData("a.cs:1,")]
    public void ALongLineOfOpenSigns_IsReadOnce(string sign)
    {
        string line = string.Concat(Enumerable.Repeat(sign, 40_000));
        var clock = System.Diagnostics.Stopwatch.StartNew();

        Check($"{line}\n\n# {line}\n\n[a](gone.md)").Should().Contain(f => f.Message.Contains("'gone.md'"));

        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(8));
    }

    /// <summary>Documents may link in a circle: the gate asks each for its headings and follows no link.</summary>
    [Fact]
    public void DocumentsThatLinkInACircle_AreReadOnceEach()
        => Check("# Here\n\n[a](DOC.md#here) [b](OTHER.md#top)").Should().BeEmpty();

    private static string Enrolled(string id) =>
        $"---\nregister_id: {id}\nproject: Dual Frontier\ncategory: A\ntier: 2\nlifecycle: Live\nowner: x\nversion: '1'\n" +
        "first_authored: '2026-01-01'\nlast_modified: '2026-01-01'\ncontent_language: en\nnext_review_due: 'null'\n---\n";
}
