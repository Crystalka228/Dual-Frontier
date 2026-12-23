using DualFrontier.Governance;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Governance.Tests;

/// <summary>G-MODULE over a made-up project: green as it stands, and red after one change for each rule.</summary>
public sealed class ModuleGateTests
{
    private const string Kernel = ModuleTree.KernelDoc;
    private const string Face = ModuleTree.FaceDoc;
    private const string Tool = ModuleTree.ToolDoc;
    private const string Engine = "src/Engine/README.md";
    private const string Words = ModuleTree.Vocabulary;

    [Fact]
    public void Green_TheWholeProject()
    {
        using var tree = new ModuleTree();

        tree.Findings().Should().BeEmpty();
    }

    private static void ShouldFind(ModuleTree tree, string subject, string says, Severity severity = Severity.Report)
    {
        Finding finding = tree.Findings().Should().ContainSingle().Subject;

        finding.Gate.Should().Be("G-MODULE");
        finding.Severity.Should().Be(severity);
        finding.Subject.Should().Be(subject);
        finding.Message.Should().Contain(says);
    }

    [Theory]
    // One owner.
    [InlineData(Face, "world.open:", "world.store:", Face, "claims the capability world.store, which native/Kernel has", "open")]
    [InlineData(Tool, "  uses:", "  provides:\n    mod-manifest: none\n  uses:", Tool, "claims the contract mod-manifest, which src/Engine has", null)]
    [InlineData(Face, "  mirrors:", "  holds:\n    system-graph: {rule: serial, state: x}\n  mirrors:", Face, "claims the state system-graph, which native/Kernel has", null)]
    // A repetition names what somebody else owns.
    [InlineData(Tool, "  uses:", "  repeats:\n    run.judge: x\n  uses:", Tool, "repeats run.judge, which no other module owns", null)]
    // Closed words.
    [InlineData(Face, "world.open:", "wrld.open:", Face, "'wrld' is no object of docs/governance/CAPABILITIES.yaml (nearest: world", null)]
    [InlineData(Face, "world.open:", "world.opne:", Face, "'opne' is no verb of docs/governance/CAPABILITIES.yaml (nearest: ", "open")]
    // A pattern of the code outside the owner and the modules that repeat it.
    [InlineData("src/Face/Calls.cs", "SetTimer()", "SetTimer() /* inDegree */", "src/Face/Calls.cs", "looks like a second 'graph'", null)]
    [InlineData("src/Engine/Part/Clock.cs", "class Clock;", "int inDegree;", "src/Engine/Part/Clock.cs", "which native/Kernel owns", null)]
    // Pointers.
    [InlineData(Tool, "tools/Front]", "tools/Front, tools/Gone]", Tool, "covers 'tools/Gone', which is no other project of the tree", null)]
    [InlineData(Tool, "tools/Front]", "tools/Front, tools/Tool]", Tool, "covers 'tools/Tool', which is no other project", null)]
    [InlineData(Tool, "tools/Front]", "tools/Front, src/Face]", Tool, "covers src/Face, which has a block of its own", null)]
    [InlineData(Kernel, "include/queue.h QUEUE_FORM", "include/gone.h QUEUE_FORM", Kernel, "queue-form: 'include/gone.h QUEUE_FORM' names no single file", null)]
    [InlineData(Kernel, "include/queue.h QUEUE_FORM", "include/queue.h GONE", Kernel, "names no version: native/Kernel/include/queue.h", null)]
    [InlineData(Kernel, "include/queue.h QUEUE_FORM", "include/queue.h", Kernel, "names no version", null)]
    [InlineData(Face, "Version.cs AbiMajor", "Gone.cs AbiMajor", Face, "kernel-abi: 'Gone.cs AbiMajor' names no single file", null)]
    [InlineData(Face, "kernel-abi: Version.cs AbiMajor", "kernel-abi: Version.cs AbiMajor\n    other-abi: none", Face, "mirrors other-abi, which no other module provides", null)]
    [InlineData(Tool, "src/Engine: Found", "src/Gone: Found", Tool, "uses 'src/Gone', which is neither a contract nor the path of a module", null)]
    [InlineData(Tool, "mod-manifest: Reads", "tools/Rules: Reads", null, "", null)]
    [InlineData(Face, "  mirrors:", "  uses:\n    kernel-abi: x\n  mirrors:", Face, "uses kernel-abi: the code shows that already", null)]
    // Versions of one contract.
    [InlineData("src/Face/Version.cs", "AbiMajor = 1", "AbiMajor = 2", "src/Face/Version.cs", "has version 2 of kernel-abi, and native/Kernel/include/api.h has 1.4", null)]
    [InlineData("native/Kernel/include/api.h", "API_MAJOR 1", "API_MAJOR 12", "src/Face/Version.cs", "has version 1 of kernel-abi, and native/Kernel/include/api.h has 12.4", null)]
    // The list of modules without a block.
    [InlineData(Words, "  - mods/Plain\n", "", "mods/Plain", "no module block speaks for it", null)]
    [InlineData(Words, "  - src/Engine/Part\n", "", "src/Engine/Part/README.md", "has no module block", null)]
    [InlineData(Words, "- mods/Plain", "- mods/Plain\n  - src/Face", Words, "without_block: src/Face has a block now", null)]
    [InlineData(Words, "- mods/Plain", "- mods/Plain\n  - tools/Front", Words, "without_block: tools/Front has a block now", null)]
    [InlineData(Words, "- mods/Plain", "- mods/Plain\n  - src/Gone", Words, "without_block: src/Gone is no module that needs a block", null)]
    [InlineData(Words, "- mods/Plain", "- mods/Plain\n  - tests/Engine.Tests", Words, "without_block: tests/Engine.Tests is no module that needs a block", null)]
    // A project file the map cannot follow.
    [InlineData("src/Bridge/Bridge.csproj", "Engine.csproj", "Engin.csproj", "src/Bridge", "the map has a gap: ProjectReference '../Engine/Engin.csproj' leads to no project", null)]
    [InlineData("src/Bridge/Bridge.csproj", "..\\Engine", "$(Root)\\Engine", "src/Bridge", "depends on what only a build knows", null)]
    [InlineData("src/Face/Face.csproj", "<ModuleKind>engine", "<ModuleKind>gmae", Face, "ModuleKind 'gmae' is none of", null)]
    public void OneChange(string file, string old, string replacement, string? subject, string says, string? wordThatLosesItsUse)
    {
        using var tree = new ModuleTree();
        tree.Replace(file, old, replacement);
        if (wordThatLosesItsUse is not null)
        {
            tree.Replace(Words, $", {wordThatLosesItsUse},", ",");
        }

        if (subject is null)
        {
            tree.Findings().Should().BeEmpty();
        }
        else
        {
            ShouldFind(tree, subject, says);
        }
    }

    [Theory]
    [InlineData("[judge, load,", "[judge, jump, load,", "no module uses the word 'jump'")]
    [InlineData("  run: {is", "  frame: {is: A picture}\n  run: {is", "no module uses the word 'frame'")]
    public void Red_AWordNobodyUses(string old, string replacement, string says)
    {
        using var tree = new ModuleTree();

        ShouldFind(tree.Replace(Words, old, replacement), Words, says);
    }

    [Fact]
    public void Red_ACoveredProjectWithTwoDocuments()
    {
        using var tree = new ModuleTree();
        tree.Replace(Face, "  mirrors:", "  covers: [tools/Front]\n  mirrors:");

        ShouldFind(tree, Tool, "covers tools/Front, which src/Face covers");
    }

    [Fact]
    public void Red_AUseThatAReferenceShows()
    {
        using var tree = new ModuleTree();
        tree.Replace(Engine, "  repeats:", "  uses:\n    src/Face: x\n  repeats:");

        ShouldFind(tree, Engine, "uses src/Face: the code shows that already");
    }

    [Fact]
    public void Red_AMirrorOfAContractThatHasNoVersion()
    {
        using var tree = new ModuleTree();
        tree.Replace(Kernel, "include/api.h API_MAJOR API_MINOR", "none");

        ShouldFind(tree, "src/Face/Version.cs", "has version 1 of kernel-abi, and native/Kernel has none");
    }

    [Fact]
    public void Green_AMirrorWithoutAVersionOfItsOwn()
    {
        using var tree = new ModuleTree();

        tree.Replace(Face, "Version.cs AbiMajor", "none").Findings().Should().BeEmpty();
    }

    // --- modules without a block ---

    [Fact]
    public void Red_TheListGrows_AlsoUnarmed()
    {
        using var tree = new ModuleTree();
        tree.Project("tools/New", string.Empty);
        ShouldFind(tree, "tools/New", "no module block speaks for it");

        tree.Replace(Words, "- mods/Plain", "- mods/Plain\n  - tools/New");
        ShouldFind(tree, Words, "without_block: tools/New is new on the list, which may only shrink", Severity.Error);
        RegisterSync.Sync(tree.Path, armed: false, "2.0", TextWriter.Null).Should().Be(1, "a map written now would hide it from the next run");
    }

    [Fact]
    public void Red_AModuleGivesItsBlockUp()
    {
        using var tree = new ModuleTree();
        tree.Write(Tool, ModuleTree.Doc("F-TOOL", string.Empty));
        tree.Replace(Words, "- mods/Plain", "- mods/Plain\n  - tools/Tool\n  - tools/Front").Replace(Words, "[judge, ", "[")
            .Replace(Words, "  run: {is: One start of the game under a tool}\n", string.Empty);

        tree.Findings().Should().HaveCount(2).And.OnlyContain(f => f.Severity == Severity.Error && f.Message.Contains("is new on the list"));
    }

    [Fact]
    public void Monitor_WhenNoEarlierMapTellsWhetherTheListGrew()
    {
        using var tree = new ModuleTree();
        tree.Write(ModuleTree.Map, "<<<<<<< ours\nmodules: [\n");

        tree.Findings().Should().BeEmpty();
        ModuleGate.Run(tree.Path, PathIndex.Walk(tree.Path), tree.Docs()).Findings
            .Should().ContainSingle(f => f.Severity == Severity.Monitor && f.Message.Contains("nobody can tell whether without_block grew"));
    }

    [Fact]
    public void AModuleOnTheList_NamesWhatItRepeats()
    {
        using var tree = new ModuleTree();
        tree.Write("src/Bridge/Order.cs", "int inDegree;\n");
        ShouldFind(tree, "src/Bridge/Order.cs", "looks like a second 'graph'");

        tree.Replace(Words, "- src/Bridge\n", "- src/Bridge:\n      graph.sort: Another output\n").Findings().Should().BeEmpty();
        tree.Replace(Words, "graph.sort: Another", "graph.open: Another");
        ShouldFind(tree, "src/Bridge", "repeats graph.open, which no other module owns");
    }

    [Fact]
    public void APatternInACoveredProject_BelongsToTheModuleThatCoversIt()
    {
        using var tree = new ModuleTree();
        tree.Write("tools/Front/Order.cs", "int inDegree;\n");
        ShouldFind(tree, "tools/Front/Order.cs", "looks like a second 'graph'");

        tree.Replace(Tool, "  uses:", "  repeats:\n    graph.sort: x\n  uses:").Findings().Should().BeEmpty();
    }

    // --- what cannot be read as written ---

    [Theory]
    [InlineData("  mirrors:", "  mirors:", "module has the unknown key 'mirors'")]
    [InlineData("    world.open: Opens a world of the kernel", "    world.open:", "module.can.world.open needs one line of text")]
    [InlineData("    world.open: Opens a world of the kernel", "    world.open: |\n      two\n      lines", "module.can.world.open needs one line of text")]
    [InlineData("    world.open:", "    World.open:", "module.can: 'World.open' is not of the form")]
    [InlineData("    world.open:", "    world:", "module.can: 'world' is not of the form")]
    [InlineData("  can:\n    world.open: Opens a world of the kernel\n", "", "module says nothing the module can do")]
    [InlineData("  mirrors:", "  covers: tools/Front\n  mirrors:", "module.covers is no list with entries")]
    [InlineData("  mirrors:", "  holds:\n    clock: {rule: alone, state: x}\n  mirrors:", "module.holds.clock.rule 'alone' is none of serial, one-caller, main-thread, between-ticks")]
    [InlineData("  mirrors:", "  holds:\n    clock: {rule: serial}\n  mirrors:", "module.holds.clock.state needs one line of text")]
    [InlineData("  mirrors:", "  holds:\n    clock: {rule: serial, state: x, by: y}\n  mirrors:", "module.holds.clock has the unknown key 'by'")]
    public void Error_ABlockThatCannotBeRead(string old, string replacement, string says)
    {
        using var tree = new ModuleTree();
        tree.Replace(Face, old, replacement);

        tree.Findings().Should().Contain(f => f.Subject == Face && f.Severity == Severity.Error && f.Message.Contains(says));
    }

    [Theory]
    [InlineData("serial")]
    [InlineData("one-caller")]
    [InlineData("main-thread")]
    [InlineData("between-ticks")]
    public void Green_EachRuleOfAHeldState(string rule)
    {
        using var tree = new ModuleTree();

        tree.Replace(Kernel, "rule: one-caller", $"rule: {rule}").Findings().Should().BeEmpty();
    }

    [Theory]
    [InlineData("modul")]
    [InlineData("modules")]
    [InlineData("Module")]
    [InlineData("moduel")]
    public void Error_ATopLevelKeyThatWasMeantToBeTheBlock(string key)
    {
        using var tree = new ModuleTree();
        tree.Write("docs/NOTE.md", ModuleTree.Doc("A-NOTE", $"{key}: x"));

        ShouldFind(tree, "docs/NOTE.md", $"the key '{key}'", Severity.Error);
    }

    [Theory]
    [InlineData("project_code")]
    [InlineData("title")]
    [InlineData("model_name")]
    public void Green_ATopLevelKeyOfAnotherMeaning(string key)
    {
        using var tree = new ModuleTree();
        tree.Write("docs/NOTE.md", ModuleTree.Doc("A-NOTE", $"{key}: x"));

        tree.Findings().Should().BeEmpty();
    }

    [Fact]
    public void Error_ABlockInADocumentOfAnotherKind()
    {
        using var tree = new ModuleTree();
        tree.Write("src/Face/NOTES.md", ModuleTree.Doc("F-NOTES", "module:\n  can:\n    run.judge: x"));

        ShouldFind(tree, "src/Face/NOTES.md", "only a module document has a module block", Severity.Error);
    }

    [Fact]
    public void Error_TwoBlocksForOneDirectory()
    {
        using var tree = new ModuleTree();
        tree.Write("src/Face/README.md", "# Face\n" + ModuleTree.Doc("F-FACE2", "module:\n  can:\n    world.open: x", string.Empty));

        ShouldFind(tree, "src/Face/README.md", $"{Face} has a module block for the same directory", Severity.Error);
    }

    [Theory]
    [InlineData("verbs:", "verb:", "the file has the unknown key 'verb'")]
    [InlineData("also: [plugin]", "aka: [plugin]", "objects.mod has the unknown key 'aka'")]
    [InlineData("{is: A mod of the game, also: [plugin]}", "{also: [plugin]}", "objects.mod.is needs one line of text")]
    [InlineData("in: [cs, cpp]", "on: [cs, cpp]", "objects.graph.trace has the unknown key 'on'")]
    [InlineData("'(?i)\\bin_?degree\\b'", "'(in_?degree'", "objects.graph.trace.pattern is no regular expression")]
    [InlineData("  - mods/Plain", "  - mods/Core", "without_block names mods/Core twice")]
    [InlineData("  mod: {is", "  graph: {is: x}\n  mod: {is", "cannot be read")]
    public void Error_AVocabularyThatCannotBeRead(string old, string replacement, string says)
    {
        using var tree = new ModuleTree();
        tree.Replace(Words, old, replacement);

        tree.Findings().Should().Contain(f => f.Subject == Words && f.Severity == Severity.Error && f.Message.Contains(says));
    }

    // --- when there is nothing to judge ---

    [Fact]
    public void Red_BlocksWithoutAVocabulary()
    {
        using var tree = new ModuleTree();
        tree.Delete(Words);

        tree.Findings().Should().HaveCount(4).And.OnlyContain(f => f.Message.Contains("docs/governance/CAPABILITIES.yaml is absent"));
    }

    [Fact]
    public void Monitor_WordsBeforeTheFirstBlock()
    {
        using var tree = new ModuleTree();
        foreach (string doc in new[] { Kernel, Face, Tool, Engine })
        {
            tree.Delete(doc);
        }

        tree.Delete(ModuleTree.Map);
        tree.Replace(Words, "- mods/Plain", "- mods/Plain\n  - native/Kernel\n  - src/Engine\n  - src/Face\n  - tools/Front\n  - tools/Tool");

        tree.Findings().Should().BeEmpty();
        ModuleGate.Run(tree.Path, PathIndex.Walk(tree.Path), tree.Docs()).Findings
            .Should().Contain(f => f.Severity == Severity.Monitor && f.Message.Contains("no module has a block yet"));
    }

    [Fact]
    public void Green_ARootWithNeither()
    {
        using var root = new TempRoot();
        root.Write("src/X/X.csproj", "<Project />");

        ModuleGate.Run(root.Path, PathIndex.Walk(root.Path), Array.Empty<Frontmatter>()).Findings.Should().BeEmpty();
    }
}
