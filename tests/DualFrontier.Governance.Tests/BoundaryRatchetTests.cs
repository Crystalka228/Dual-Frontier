using System.Xml.Linq;
using AwesomeAssertions;
using DualFrontier.Governance;
using Xunit;

namespace DualFrontier.Governance.Tests;

/// <summary>
/// Holds rule B-1 of GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY: no engine assembly references a game
/// assembly. The edges are read from the project files, project references and
/// <c>InternalsVisibleTo</c> grants alike, and must equal the baselines below.
///
/// <para>
/// A baseline only shrinks; a new edge is a violation of the rule and not a new baseline. When an
/// analyzer rule holds the boundary, this class goes: two owners of one rule can disagree.
/// </para>
/// </summary>
public sealed class BoundaryRatchetTests
{
    private static readonly string[] EngineAssemblies =
    {
        "DualFrontier.Contracts",
        "DualFrontier.Core",
        "DualFrontier.Core.Interop",
        "DualFrontier.Runtime",
        "DualFrontier.Application",
        "DualFrontier.Launcher",
        "DualFrontier.DevBridge",
        "DualFrontier.Crypto.Future",
    };

    // Whole names, so "DualFrontier.Systems.Tests" is not taken for "DualFrontier.Systems".
    private static readonly HashSet<string> GameAssemblies = new(StringComparer.Ordinal)
    {
        "DualFrontier.Components",
        "DualFrontier.Events",
        "DualFrontier.Systems",
        "DualFrontier.AI",
        "DualFrontier.Persistence",
    };

    // An edge reads "<engine> -> <game>". No project reference crosses the boundary.
    private static readonly HashSet<string> ProjectReferenceBaseline = new(StringComparer.Ordinal);

    private static readonly HashSet<string> InternalsVisibleToBaseline = new(StringComparer.Ordinal)
    {
        "DualFrontier.Core -> DualFrontier.Systems",
    };

    [Fact]
    public void EveryProjectOfSrc_IsEitherEngineOrGame()
    {
        IEnumerable<string?> projects = Directory
            .EnumerateFiles(Path.Combine(RepoPaths.RepoRoot(), "src"), "*.csproj", SearchOption.AllDirectories)
            .Select(Path.GetFileNameWithoutExtension);

        EngineAssemblies.Concat(GameAssemblies).Should().BeEquivalentTo(projects,
            "rule B-1 cannot see a project that stands in neither list");
    }

    [Fact]
    public void EngineToGame_ProjectReferenceEdges_EqualFrozenBaseline()
    {
        HashSet<string> measured = MeasureEngineToGameEdges(
            csproj => References(csproj, "ProjectReference").Select(ProjectFileStem));

        measured.Should().BeEquivalentTo(ProjectReferenceBaseline,
            "boundary law B-1 (docs/architecture/GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY.md): no engine " +
            "assembly may ProjectReference a game assembly beyond the frozen migration baseline. A new " +
            "edge is forbidden; a removed edge means the migration shrank the boundary -- update " +
            "ProjectReferenceBaseline and record the census delta in the commit body.");
    }

    [Fact]
    public void EngineToGame_InternalsVisibleTo_EqualFrozenBaseline()
    {
        HashSet<string> measured = MeasureEngineToGameEdges(
            csproj => References(csproj, "InternalsVisibleTo"));

        measured.Should().BeEquivalentTo(InternalsVisibleToBaseline,
            "boundary law B-1: the only sanctioned engine->game InternalsVisibleTo grant is " +
            "DualFrontier.Core -> DualFrontier.Systems (already flagged removable). A new engine->game " +
            "grant is forbidden; a removed one shrinks the boundary -- update InternalsVisibleToBaseline " +
            "and record the census delta in the commit body.");
    }

    private static HashSet<string> MeasureEngineToGameEdges(Func<XDocument, IEnumerable<string>> targets)
    {
        string srcRoot = Path.Combine(RepoPaths.RepoRoot(), "src");
        var edges = new HashSet<string>(StringComparer.Ordinal);

        foreach (string engine in EngineAssemblies)
        {
            string csprojPath = Path.Combine(srcRoot, engine, engine + ".csproj");
            File.Exists(csprojPath).Should().BeTrue($"engine project {engine} must exist under src/");

            XDocument doc = XDocument.Load(csprojPath);
            foreach (string target in targets(doc))
            {
                if (GameAssemblies.Contains(target))
                {
                    edges.Add($"{engine} -> {target}");
                }
            }
        }

        return edges;
    }

    // By local name, whatever XML namespace the file carries.
    private static IEnumerable<string> References(XDocument csproj, string itemName) =>
        csproj.Descendants()
            .Where(e => e.Name.LocalName == itemName)
            .Select(e => (string?)e.Attribute("Include"))
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v!.Trim());

    // "..\DualFrontier.Components\DualFrontier.Components.csproj" -> "DualFrontier.Components".
    private static string ProjectFileStem(string include) =>
        Path.GetFileNameWithoutExtension(include.Replace('\\', '/'));
}
