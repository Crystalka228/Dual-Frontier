using AwesomeAssertions;
using DualFrontier.Governance;
using Xunit;

namespace DualFrontier.Governance.Tests;

/// <summary>
/// Holds rule B-1 of GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY: no engine assembly references a game
/// assembly. Which project is engine and which is game says its property <c>ModuleKind</c>, and the
/// edges, project references and <c>InternalsVisibleTo</c> grants alike, are read from the project
/// files; both come from the module map. The edges must equal the baselines below.
///
/// <para>
/// A baseline only shrinks; a new edge is a violation of the rule and not a new baseline. When an
/// analyzer rule holds the boundary, this class goes: two owners of one rule can disagree.
/// </para>
/// </summary>
public sealed class BoundaryRatchetTests
{
    // An edge reads "<engine> -> <game>". No project reference crosses the boundary.
    private static readonly HashSet<string> ProjectReferenceBaseline = new(StringComparer.Ordinal);

    private static readonly HashSet<string> InternalsVisibleToBaseline = new(StringComparer.Ordinal)
    {
        "DualFrontier.Core -> DualFrontier.Systems",
    };

    private static readonly IReadOnlyList<Module> Projects = ModuleMap
        .Derive(RepoPaths.RepoRoot(), PathIndex.Walk(RepoPaths.RepoRoot()), Array.Empty<Frontmatter>())
        .Modules.Where(m => m.Project is not null).ToList();

    [Fact]
    public void EveryProjectOfSrc_SaysWhetherItIsEngineOrGame()
    {
        Module[] src = Projects.Where(p => p.Path.StartsWith("src/", StringComparison.Ordinal)).ToArray();

        src.Should().Contain(p => p.Kind == "engine").And.Contain(p => p.Kind == "game");
        src.Where(p => p.Kind is not ("engine" or "game")).Select(p => $"{p.Path}: {p.Kind}").Should().BeEmpty(
            "a project of neither kind is checked by no boundary rule: its project file needs " +
            "<ModuleKind>engine</ModuleKind> or <ModuleKind>game</ModuleKind>");
        Projects.Where(p => p.Kind == ModuleMap.Undeclared).Select(p => p.Path).Should().BeEmpty();
    }

    [Fact]
    public void EngineToGame_ProjectReferenceEdges_EqualFrozenBaseline()
    {
        EdgesToTheGame(engine => engine.References.Select(r => Projects.Single(p => p.Path == r.Target).Name))
            .Should().BeEquivalentTo(ProjectReferenceBaseline,
                "boundary law B-1 (docs/architecture/GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY.md): no engine " +
                "assembly may ProjectReference a game assembly beyond the baseline. A new edge is forbidden; " +
                "a removed edge means the boundary shrank -- update ProjectReferenceBaseline and record the " +
                "census delta in the commit body.");
    }

    [Fact]
    public void EngineToGame_InternalsVisibleTo_EqualFrozenBaseline()
    {
        // A grant that waits for a build property reads "<assembly> when <property>".
        EdgesToTheGame(engine => engine.Project!.Friends.Select(f => f.Split(" when ")[0]))
            .Should().BeEquivalentTo(InternalsVisibleToBaseline,
                "boundary law B-1: the only sanctioned engine->game InternalsVisibleTo grant is " +
                "DualFrontier.Core -> DualFrontier.Systems. A new engine->game grant is forbidden; a " +
                "removed one shrinks the boundary -- update InternalsVisibleToBaseline and record the " +
                "census delta in the commit body.");
    }

    private static HashSet<string> EdgesToTheGame(Func<Module, IEnumerable<string>> namesOf)
    {
        HashSet<string> game = Projects.Where(p => p.Kind == "game").Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        return Projects.Where(p => p.Kind == "engine")
            .SelectMany(engine => namesOf(engine).Where(game.Contains).Select(name => $"{engine.Name} -> {name}"))
            .ToHashSet(StringComparer.Ordinal);
    }
}
