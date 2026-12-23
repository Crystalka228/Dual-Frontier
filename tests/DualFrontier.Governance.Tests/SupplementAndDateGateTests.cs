using DualFrontier.Governance;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Governance.Tests;

/// <summary>
/// The supplement is readable, its ids are unique and resolve a pointer, its own pointers
/// and paths resolve, and the two document dates have the YYYY-MM-DD form (FRAMEWORK 14.3,
/// 14.5). Each case runs the command over a scratch corpus, so it proves the gate as it gates.
/// </summary>
public sealed class SupplementAndDateGateTests
{
    private const string Artifact = "src/Artifact.cs";

    private static string Markdown(string id, string firstAuthored = "2026-07-15", params string[] extra) =>
        "---\n" +
        $"register_id: {id}\n" +
        "project: Dual Frontier\ncategory: D\ntier: 3\nlifecycle: EXECUTED\nowner: Crystalka\n" +
        $"version: '1.0'\nfirst_authored: {firstAuthored}\nlast_modified: 2026-07-15\n" +
        "content_language: en\nnext_review_due: null\n" +
        string.Concat(extra.Select(line => line + "\n")) +
        "---\n\n# A document\n";

    private static string Supplement(string path, params string[] extra) =>
        "documents:\n- register_id: DOC-F-ARTIFACT\n" +
        $"  path: {path}\n" +
        string.Concat(extra.Select(line => $"  {line}\n"));

    private static (int Exit, string Output) Validate(TempRoot root)
    {
        var output = new StringWriter();
        int exit = RegisterSync.Validate(root.Path, armed: true, output);
        return (exit, output.ToString());
    }

    [Theory]
    [InlineData("deprecated_by: DOC-F-ARTIFACT")]
    [InlineData("superseded_by: DOC-F-ARTIFACT")]
    public void APointerAtASupplementIdResolves(string pointer)
    {
        using var root = new TempRoot();
        root.Write(Artifact, "// artifact\n");
        root.Write("docs/governance/REGISTER_SUPPLEMENT.yaml", Supplement(Artifact));
        root.Write("docs/OLD.md", Markdown("DOC-D-OLD", extra: pointer));

        var (exit, output) = Validate(root);

        exit.Should().Be(0, output);
    }

    [Fact]
    public void SupersedingASupplementEntryResolvesThroughThePointerOfThatEntry()
    {
        using var root = new TempRoot();
        root.Write(Artifact, "// artifact\n");
        root.Write("docs/governance/REGISTER_SUPPLEMENT.yaml", Supplement(Artifact, "superseded_by: DOC-D-NEW"));
        root.Write("docs/NEW.md", Markdown("DOC-D-NEW", extra: "supersedes: [DOC-F-ARTIFACT]"));

        var (exit, output) = Validate(root);

        exit.Should().Be(0, output);
    }

    [Fact]
    public void SupersedingASupplementEntryWithoutAPointerIsReported()
    {
        using var root = new TempRoot();
        root.Write(Artifact, "// artifact\n");
        root.Write("docs/governance/REGISTER_SUPPLEMENT.yaml", Supplement(Artifact));
        root.Write("docs/NEW.md", Markdown("DOC-D-NEW", extra: "supersedes: [DOC-F-ARTIFACT]"));

        var (exit, output) = Validate(root);

        exit.Should().Be(1, output);
        output.Should().Contain("no resolving superseded_by");
    }

    [Theory]
    [InlineData("src/Gone.cs")]
    [InlineData("\"\"")]
    public void ASupplementEntryWhosePathIsNotAFileIsReported(string path)
    {
        using var root = new TempRoot();
        root.Write("docs/governance/REGISTER_SUPPLEMENT.yaml", Supplement(path));

        var (exit, output) = Validate(root);

        exit.Should().Be(1, output);
        output.Should().Contain("[G-PATH] DOC-F-ARTIFACT");
    }

    // Both spellings name an existing file: the absolute one is refused as rooted,
    // the relative one only because it resolves outside the root.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASupplementPathOutsideTheRootIsReported(bool climbs)
    {
        using var root = new TempRoot();
        using var elsewhere = new TempRoot();
        elsewhere.Write("Artifact.cs", "// artifact\n");
        string directory = climbs ? Path.GetRelativePath(root.Path, elsewhere.Path) : elsewhere.Path;
        root.Write("docs/governance/REGISTER_SUPPLEMENT.yaml",
            Supplement(Path.Combine(directory, "Artifact.cs")));

        var (exit, output) = Validate(root);

        exit.Should().Be(1, output);
        output.Should().Contain("[G-PATH] DOC-F-ARTIFACT");
    }

    [Fact]
    public void ASupplementIdThatADocumentAlreadyUsesIsAnError()
    {
        using var root = new TempRoot();
        root.Write(Artifact, "// artifact\n");
        root.Write("docs/governance/REGISTER_SUPPLEMENT.yaml",
            $"documents:\n- register_id: DOC-D-A\n  path: {Artifact}\n");
        root.Write("docs/A.md", Markdown("DOC-D-A"));

        var (exit, output) = Validate(root);

        exit.Should().Be(1, output);
        output.Should().Contain("ERROR  [G-UNIQUE] DOC-D-A");
    }

    [Theory]
    [InlineData("superseded_by: DOC-Z-NOWHERE")]
    [InlineData("deprecated_by: DOC-Z-NOWHERE")]
    [InlineData("supersedes: [DOC-Z-NOWHERE]")]
    public void APointerOfASupplementEntryAtAnUnknownIdIsReported(string pointer)
    {
        using var root = new TempRoot();
        root.Write(Artifact, "// artifact\n");
        root.Write("docs/governance/REGISTER_SUPPLEMENT.yaml", Supplement(Artifact, pointer));

        var (exit, output) = Validate(root);

        exit.Should().Be(1, output);
        output.Should().Contain("[G-XREF] DOC-F-ARTIFACT").And.Contain("DOC-Z-NOWHERE");
    }

    // A sync that read such a file as empty would drop every entry from the derived
    // register, so the finding blocks an unarmed run too.
    [Theory]
    [InlineData("document:\n- register_id: DOC-F-ARTIFACT\n")]
    [InlineData("documents:\n")]
    [InlineData("")]
    [InlineData("documents: none\n")]
    public void ASupplementWithoutAReadableDocumentsListBlocksSync(string content)
    {
        using var root = new TempRoot();
        root.Write("docs/governance/REGISTER_SUPPLEMENT.yaml", content);
        var output = new StringWriter();

        int exit = RegisterSync.Sync(root.Path, armed: false, registerVersion: "1.0", output);

        exit.Should().Be(1, output.ToString());
        output.ToString().Should().Contain("ERROR  [G-SCHEMA] docs/governance/REGISTER_SUPPLEMENT.yaml");
        File.Exists(RepoPaths.RegisterPath(root.Path)).Should().BeFalse();
    }

    [Theory]
    [InlineData("2026-5-1")]
    [InlineData("2026-05-XX")]
    [InlineData("2026-02-30")]
    [InlineData("'2026-07-15T10:00:00'")]
    [InlineData("null")]
    public void ADateThatIsNotACalendarDateInTheIsoFormIsAnError(string date)
    {
        using var root = new TempRoot();
        root.Write("docs/A.md", Markdown("DOC-D-A", firstAuthored: date));

        var (exit, output) = Validate(root);

        exit.Should().Be(1, output);
        output.Should().Contain("ERROR  [G-SCHEMA] DOC-D-A: first_authored");
    }

    [Fact]
    public void LastModifiedIsHeldToTheSameForm()
    {
        var findings = Validators.ValidateSchema(Fixture.Doc(("last_modified", "15.07.2026"))).ToList();

        findings.Should().ContainSingle(f => f.Severity == Severity.Error && f.Message.Contains("last_modified"));
    }

    [Theory]
    [InlineData("2026-07-15")]
    [InlineData("'2028-02-29'")]
    public void ACalendarDateInTheIsoFormIsAccepted(string date)
    {
        using var root = new TempRoot();
        root.Write("docs/A.md", Markdown("DOC-D-A", firstAuthored: date));

        var (exit, output) = Validate(root);

        exit.Should().Be(0, output);
    }
}
