using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Analyzers.Tests;

/// <summary>
/// The ratchet over provenance in comments and over the debt-marker form (CODING_STANDARDS
/// sections 5.2 and 6.2), measured by <see cref="CommentLaw"/> over the tracked C# of src and
/// tests. Every pin is EXACT, per family and root, as matches and files (the contract of
/// <see cref="CensusMetaTests"/>): a commit that moves a number, up or down, sets the pin in the
/// same commit. A pin is the backlog that stands, not a licence to add to it.
/// </summary>
public sealed class CommentLawMetaTests
{
    private static readonly string[] Roots = { "src", "tests" };

    private static readonly Dictionary<(string Family, string Root), (int Matches, int Files)> Pins = new()
    {
        { ("bare TODO", "src"), (92, 44) },
        { ("bare TODO", "tests"), (1, 1) },
        { ("brief", "src"), (2, 2) },
        { ("brief", "tests"), (5, 5) },
        { ("campaign", "src"), (0, 0) },
        { ("campaign", "tests"), (5, 4) },
        { ("commit hash", "src"), (0, 0) },
        { ("commit hash", "tests"), (0, 0) },
        { ("decision record", "src"), (61, 41) },
        { ("decision record", "tests"), (37, 22) },
        { ("ledger row", "src"), (10, 8) },
        { ("ledger row", "tests"), (21, 19) },
        { ("lesson", "src"), (5, 5) },
        { ("lesson", "tests"), (7, 5) },
        { ("milestone", "src"), (294, 117) },
        { ("milestone", "tests"), (261, 114) },
        { ("phase", "src"), (71, 41) },
        { ("phase", "tests"), (24, 15) },
        { ("pull request", "src"), (0, 0) },
        { ("pull request", "tests"), (16, 10) },
    };

    // [ReservedStub] reasons in src that name a phase, a cascade, a lesson or a milestone.
    private static readonly (int Sites, int Files) StubReasonPin = (26, 11);

    [Fact]
    public void ProvenanceInComments_MatchesExactPins()
    {
        var measured = Measure();

        string[] moved = measured
            .Where(m => !Pins.TryGetValue(m.Key, out var pin) || pin != m.Value)
            .Select(m => $"{m.Key.Family} in {m.Key.Root}")
            .ToArray();
        string paste = string.Join(
            "\n",
            measured.Select(m =>
                $"        {{ (\"{m.Key.Family}\", \"{m.Key.Root}\"), ({m.Value.Matches}, {m.Value.Files}) }},"));

        moved.Should().BeEmpty(
            "every family is pinned exactly; set the pins in the commit that moves them. Measured:\n{0}\n",
            paste);
        Pins.Keys.Should().BeSubsetOf(measured.Keys, "a pin that nothing measures holds nothing");
    }

    [Fact]
    public void ReservedStubReasonsThatNameHistory_MatchExactPin()
    {
        int[] perFile = RepoTree.TrackedCsFiles("src")
            .Select(file => CommentLaw.HistoricStubReasons(RepoTree.Read(file)).Count())
            .Where(n => n > 0)
            .ToArray();

        (perFile.Sum(), perFile.Length).Should().Be(
            StubReasonPin,
            "a reason names what activates the surface (CODING_STANDARDS section 5.1). Measured: StubReasonPin = ({0}, {1});",
            perFile.Sum(),
            perFile.Length);
    }

    [Fact]
    public void EveryDebtMarker_NamesAnOpenLedgerRow()
    {
        var open = new HashSet<string>(StringComparer.Ordinal);
        foreach (string line in RepoTree.Read("docs/LEDGER.md").Split('\n'))
        {
            // A cell takes a pipe only behind a backslash; the fourth cell is the State.
            string[] cells = Regex.Split(line, @"(?<!\\)\|");
            if (cells.Length > 5 && cells[4].Trim().StartsWith("OPEN", StringComparison.Ordinal))
            {
                open.Add(cells[1].Trim());
            }
        }

        open.Should().NotBeEmpty("the live ledger must be readable");

        string[] unowned = Roots
            .SelectMany(RepoTree.TrackedCsFiles)
            .SelectMany(file => CommentLaw.DebtOwners(RepoTree.Read(file))
                .Where(row => !open.Contains(row))
                .Select(row => $"{file}: {row}"))
            .ToArray();

        unowned.Should().BeEmpty("a TODO(F-n) marker names a row that is OPEN in docs/LEDGER.md");
    }

    [Fact]
    public void ALawfulCitation_IsNoHit()
    {
        const string source = """
            /// <summary>
            /// The native kernel owns component storage (К-L8; PA-002; DFK022, DFL025_A, DF999).
            /// Capability verbs: MOD_OS_ARCHITECTURE section 3.2 (capability verbs).
            /// </summary>
            class Sample
            {
                // TODO(F-103): lease registry. The waiver below retires with F-46.
                // Phase 2: arrival check.
            }
            """;

        CommentLaw.CommentHits(source).Should().BeEmpty();
        CommentLaw.DebtOwners(source).Should().Equal("F-103");
    }

    [Fact]
    public void ASentenceWithAWaveAPullRequestAndALedgerRow_IsThreeHits()
    {
        const string source = """
            class Sample
            {
                // Added in W4 by PR
                // #12, see F-12.
                private const string NotAComment = "W5, PR #13, F-13";
            }
            """;

        CommentLaw.CommentHits(source).Select(h => h.Family)
            .Should().BeEquivalentTo("milestone", "pull request", "ledger row");
    }

    [Fact]
    public void ABareTodoAndAHistoricStubReason_AreHits()
    {
        const string source = """
            class Sample
            {
                // TODO: later.
                [ReservedStub(ReservedStubPurpose.ArchitecturalSketch, "waits for the combat " + "cascade")]
                void A() { }

                [ReservedStub(ReservedStubPurpose.ArchitecturalSketch, "TODO(F-103): the lease registry")]
                void B() { }
            }
            """;

        CommentLaw.CommentHits(source).Select(h => h.Family).Should().Equal(CommentLaw.BareTodo);
        CommentLaw.HistoricStubReasons(source).Should().ContainSingle().Which.Should().Be("waits for the combat cascade");
    }

    private static SortedDictionary<(string Family, string Root), (int Matches, int Files)> Measure()
    {
        var measured = new SortedDictionary<(string, string), (int, int)>();
        foreach (string root in Roots)
        {
            foreach (string family in CommentLaw.Families)
            {
                measured[(family, root)] = (0, 0);
            }

            foreach (string file in RepoTree.TrackedCsFiles(root))
            {
                foreach (var family in CommentLaw.CommentHits(RepoTree.Read(file)).GroupBy(h => h.Family))
                {
                    (int matches, int files) = measured[(family.Key, root)];
                    measured[(family.Key, root)] = (matches + family.Count(), files + 1);
                }
            }
        }

        return measured;
    }
}
