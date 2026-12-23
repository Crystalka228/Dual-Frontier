using System.Text.Json;
using DualFrontier.Governance;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Governance.Tests;

/// <summary>
/// Each question over a made-up project: what is answered, what an answer says it did not look at, and the
/// exit code.
/// </summary>
public sealed class MapQueriesTests
{
    private static (int Exit, string Text) Ask(params string[] words)
    {
        using var tree = new ModuleTree();
        return tree.Ask(words);
    }

    // --- who-does ---

    [Theory]
    [InlineData("graph.sort")]
    [InlineData("sort")]
    [InlineData("sort graph")]
    [InlineData("Topological-Sort")]
    [InlineData("sorting the graphs")]
    [InlineData("who sorts a graph")]
    public void WhoDoes_TheVerb_NamesTheOwner(string question)
    {
        (int exit, string text) = Ask("who-does", question);

        exit.Should().Be(0);
        text.Should().Contain("\nanswer: graph.sort: native/Kernel, and written again elsewhere\nby_name:\n");
        text.Should().Contain("graph.sort: native/Kernel -- Puts systems into phases").And.Contain("src/Engine -- One linear order, not phases");
    }

    [Theory]
    [InlineData("graph")]
    [InlineData("topological")]
    [InlineData("topol")]
    public void WhoDoes_OnlyTheObject_CallsNobodyTheOwner(string question)
    {
        (int exit, string text) = Ask("who-does", question);

        exit.Should().Be(0);
        text.Should().Contain("known to be done with 'graph': sort; no module says that it does anything else with it");
        text.Should().Contain("\nsame_object_other_act:\n").And.NotContain("\nby_name:");
    }

    [Fact]
    public void WhoDoes_AWordOfTheSentence_IsSaidToBeOne_BesideAHitByName()
    {
        Ask("who-does", "phases").Text.Should().Contain("answer: no capability has that name; the words stand in the sentence of graph.sort");
        Ask("who-does", "put system phase").Text.Should().Contain("\nby_sentence:\n");

        using var tree = new ModuleTree();
        tree.Replace(ModuleTree.ToolDoc, "Says whether a run ended as intended", "Loads a run and says how it ended");
        string both = tree.Ask("who-does", "load").Text;
        both.Should().Contain("answer: mod.load: src/Engine. the words stand also in the sentence of run.judge");
        both.Should().Contain("\nby_name:\n").And.Contain("\nby_sentence:\n");
    }

    [Theory]
    [InlineData("logic")]
    [InlineData("ort")]
    [InlineData("nto phases")]
    [InlineData("sort world")]
    [InlineData("the graph of clocks")]
    public void WhoDoes_AWordThatBeginsNone_OrOneTooMany_IsNoHit(string question)
    {
        (int exit, string text) = Ask("who-does", question);

        exit.Should().Be(1);
        text.Should().Contain("no module that has a block says that it does; that is no proof that nobody does");
        text.Should().NotContain("nearest_known");
    }

    [Fact]
    public void WhoDoes_AlwaysShowsTheFilesOfThatName()
    {
        Ask("who-does", "graph").Text.Should().Contain("answer: files have that name: native/Kernel/src/graph.cpp. known to be done with 'graph'");
        Ask("who-does", "frame clock").Text.Should().Contain("files_of_that_name: src/Engine/Part/Clock.cs");
        Ask("who-does", "ock").Text.Should().NotContain("files_of_that_name");

        using var tree = new ModuleTree();
        tree.Write("tests/Shared/TempFolder.cs", "class TempFolder;\n");
        tree.Ask("who-does", "temporary folder").Text.Should().Contain("answer: files have that name: tests/Shared/TempFolder.cs");
    }

    [Fact]
    public void WhoDoes_ShowsTheFilesWithMostOfTheWords_AndCountsTheRest()
    {
        using var tree = new ModuleTree();
        tree.Write("src/Engine/PngEncoder.cs", "class PngEncoder;\n");
        for (int i = 0; i < 12; i++)
        {
            tree.Write($"src/Engine/Png{(char)('A' + i)}x.cs", "class X;\n");
        }

        tree.Write("tests/Engine.Tests/PngEncoderTests.cs", "class X;\n");
        tree.Ask("who-does", "encode png").Text.Should().Contain("files_of_that_name: src/Engine/PngEncoder.cs, and 12 more by one word or another\n");
        string many = tree.Ask("who-does", "png").Text;
        many.Should().Contain("PngAx.cs").And.Contain("PngIx.cs").And.NotContain("PngJx.cs").And.Contain("and 3 more").And.NotContain("tests/");
    }

    [Fact]
    public void WhoDoes_GivesEachWordItsTurn_TheRareOneFirst()
    {
        using var tree = new ModuleTree();
        foreach (string name in new[] { "ModA", "ModB", "ModC", "ZipFile", "ZipIt" })
        {
            tree.Write($"src/Engine/{name}.cs", "class X;\n");
        }

        tree.Ask("who-does", "zip a mod").Text.Should().Contain("files_of_that_name:\n  - src/Engine/ZipFile.cs\n  - src/Engine/ModA.cs\n  - src/Engine/ZipIt.cs\n  - src/Engine/ModB.cs\n");
    }

    [Fact]
    public void WhoDoes_OneWordTooMany_StillLeadsToWhatFitsTheOthers()
    {
        (int exit, string text) = Ask("who-does", "sort the mods in a graph by colour");

        exit.Should().Be(1);
        text.Should().Contain("some of the words fit the capabilities below");
        text.Should().Contain("fit_some_of_the_words: graph.sort (sort, graph): native/Kernel -- Puts systems into phases");
        Ask("who-does", "nto colour").Text.Should().NotContain("fit_some_of_the_words");
        Ask("who-does", "sort graph").Text.Should().NotContain("fit_some_of_the_words");
    }

    [Theory]
    [InlineData("logging", "Log.cs", true)]
    [InlineData("running", "RunStore.cs", true)]
    [InlineData("encoding", "PngEncoder.cs", true)]
    [InlineData("validation", "Validator.cs", true)]
    [InlineData("validate", "Validation.cs", true)]
    [InlineData("files", "Filter.cs", false)]
    [InlineData("file", "Filter.cs", false)]
    [InlineData("bus", "Bucket.cs", false)]
    [InlineData("log", "Catalog.cs", false)]
    [InlineData("string", "Stream.cs", false)]
    [InlineData("strings", "StringPool.cs", true)]
    public void Search_KnowsTheFormsOfAWord_AndNotItsInside(string word, string file, bool found)
    {
        new CapabilitySearch(word).FoundInFile(file).Count.Should().Be(found ? 1 : 0);
    }

    [Fact]
    public void WhoDoes_ShowsTheFilesOfThePattern_AndSaysWhereItDidNotLook()
    {
        string graph = Ask("who-does", "graph").Text;
        graph.Should().Contain("code_by_pattern:\n  graph: native/Kernel/src/graph.cpp, src/Engine/Order.cs");
        graph.Should().Contain("the code, by the pattern of 'graph' in cs, cpp files, tests left out");

        Ask("who-does", "run").Text.Should().Contain("not the code for run, which has no pattern");
    }

    [Fact]
    public void WhoDoes_PointsAtStatesContractsAndModulesOfThatName()
    {
        Ask("who-does", "manifest").Text.Should().Contain("contract mod-manifest (map who-uses mod-manifest)");
        Ask("who-does", "system graph").Text.Should().Contain("state system-graph, held by native/Kernel, rule one-caller");
        Ask("who-does", "bridge").Text.Should().Contain("module src/Bridge");
    }

    [Fact]
    public void TheModulesWithoutABlock_AreCountedInTheText_AndNamedInTheJson()
    {
        string text = Ask("who-does", "nothing").Text;
        text.Should().Contain("what 5 modules can do, use or hold: they have no block yet and stand in without_block of docs/governance/CAPABILITIES.yaml");
        text.Should().NotContain("mods/Plain");

        using JsonDocument json = JsonDocument.Parse(Ask("who-does", "nothing", "--json").Text);
        json.RootElement.GetProperty("modules_without_a_block").EnumerateArray().Select(m => m.GetString())
            .Should().Equal("mods/Core", "mods/Plain", "src/Bridge", "src/Engine/Part", "tools/Rules");
    }

    // --- who-uses ---

    [Fact]
    public void WhoUses_AContract_NamesMirrorsImportsDeclaredUsesAndTests()
    {
        (int exit, string text) = Ask("who-uses", "kernel-abi");

        exit.Should().Be(0);
        text.Should().Contain("answer: src/Face\n").And.Contain("version: 1.4").And.Contain("started_by_hand: tests/Face.Smoke");
        text.Should().Contain("may_use_it_through_a_mirror: src/Engine").And.Contain("product: src/Face/Calls.cs");
        Ask("who-uses", "mod-manifest").Text.Should().Contain("tools/Tool -- Reads the file by its name");
    }

    [Fact]
    public void WhoUses_AContract_NamesAProjectThatCompilesAFileOfItsProvider()
    {
        using var tree = new ModuleTree();
        tree.Project("tools/Tool", "<ItemGroup><Compile Include=\"..\\..\\src\\Engine\\Order.cs\" /></ItemGroup>");

        tree.Ask("who-uses", "mod-manifest").Text.Should().Contain("compiles_sources_of_the_provider: tools/Tool\n");
        tree.Ask("who-uses", "kernel-abi").Text.Should().NotContain("compiles_sources_of_the_provider");
    }

    [Fact]
    public void WhoUses_AContractWithoutAKnownUser_IsNotAnswered()
    {
        (int exit, string text) = Ask("who-uses", "queue-form");

        exit.Should().Be(1);
        text.Should().Contain("the map found no user").And.Contain("not_known:");
    }

    [Theory]
    [InlineData("src/Face")]
    [InlineData("Face")]
    [InlineData("face")]
    public void WhoUses_AModule_ByPathOrName(string name)
    {
        (int exit, string text) = Ask("who-uses", name);

        exit.Should().Be(0);
        text.Should().Contain("referenced_by: src/Engine\n").And.Contain("referenced_by_test_code: tests/Face.Smoke\n");
        text.Should().Contain("reached_through_them_by: mods/Core, src/Bridge, tests/Engine.Tests\n").And.Contain("sees_its_internals: Demo.Engine");
    }

    [Fact]
    public void WhoUses_AModule_NamesConditionBuildOrderAnalyzerImportsAndTheGame()
    {
        Ask("who-uses", "src/Bridge").Text.Should().Contain("referenced_by: src/Engine when Bridge=true");
        Ask("who-uses", "tools/Tool").Text.Should().Contain("built_before: mods/Core").And.Contain("referenced_by: tools/Front");
        Ask("who-uses", "tools/Rules").Text.Should().Contain("analyzes: src/Bridge, src/Engine, src/Face");
        Ask("who-uses", "native/Kernel").Text.Should().Contain("imports_its_c_abi: src/Face");
        Ask("who-uses", "demo.core").Text.Should().Contain("the game loads it as a root mod");
        Ask("who-uses", "src/Engine").Text.Should().Contain("tools/Tool -- Found on disk and started as a process");
    }

    [Fact]
    public void WhoUses_AModuleNobodyReferences_IsExitOne()
    {
        (int exit, string text) = Ask("who-uses", "mods/Plain");

        exit.Should().Be(1);
        text.Should().Contain("the map found no project that references it").And.Contain("loaded or a program that is started at run time");
    }

    [Fact]
    public void WhoUses_AnEntryPoint()
    {
        (int exit, string text) = Ask("who-uses", "df_open");

        exit.Should().Be(0);
        text.Should().Contain("imported in src/Face/Calls.cs").And.Contain("exported_in: native/Kernel/include/api.h").And.Contain("contracts: kernel-abi");
        Ask("who-uses", "df_queue_save").Exit.Should().Be(1);
        Ask("who-uses", "df_opn").Text.Should().Contain("nearest_known: df_open");
    }

    [Fact]
    public void WhoUses_AnUnknownName_AndANameOfSeveral()
    {
        (int exit, string text) = Ask("who-uses", "kernel-api");
        exit.Should().Be(1);
        text.Should().Contain("nearest_known: kernel-abi").And.Contain("they have no block yet");

        using var tree = new ModuleTree();
        tree.Project("tools/Other/Face", string.Empty);
        (exit, text) = tree.Ask("who-uses", "Face");
        exit.Should().Be(2);
        text.Should().Contain("fits several modules").And.Contain("src/Face, tools/Other/Face");
    }

    // --- if-changed ---

    [Fact]
    public void IfChanged_TheSourceOfAContract_NamesItsPartiesAndTheirTests()
    {
        (int exit, string text) = Ask("if-changed", "native/Kernel/include/api.h");

        exit.Should().Be(0);
        text.Should().Contain("module: native/Kernel (engine)").And.Contain("contract: kernel-abi -- this file states it");
        text.Should().Contain("contract: queue-form -- of the same module").And.Contain("other_parties: src/Face");
        text.Should().Contain("holds: system-graph (one-caller)").And.Contain("whether a contract really changed");
        text.Should().Contain("started_by_hand: tests/Face.Smoke");
    }

    [Fact]
    public void IfChanged_AContract_CallsForTheTestsOfItsParties_ThoughNoneNamesTheModule()
    {
        using var tree = new ModuleTree();
        tree.Project("tests/Face.Tests", "<ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" />" +
            "<ProjectReference Include=\"..\\..\\src\\Face\\Face.csproj\" /></ItemGroup>");

        tree.Ask("if-changed", "native/Kernel/include/api.h").Text.Should().Contain("answer: run tests/Face.Tests, which name a party to its contracts; reached through other projects: tests/Engine.Tests\n");
        tree.Ask("if-changed", "native/Kernel/src/graph.cpp").Text.Should().Contain("answer: run tests/Face.Tests, which name a party to its contracts; reached through other projects: tests/Engine.Tests\n");
    }

    [Fact]
    public void IfChanged_AFileThatHoldsARepeatedRule_NamesTheOtherPlaces()
    {
        (_, string text) = Ask("if-changed", "Order.cs");

        text.Should().Contain("path: src/Engine/Order.cs").And.Contain("object: graph -- ").And.Contain("files: native/Kernel/src/graph.cpp");
        text.Should().Contain("answer: run tests/Engine.Tests").And.Contain("referenced_by: mods/Core, src/Bridge");
    }

    [Fact]
    public void IfChanged_ADirectoryInAProject_IsTestedWithTheProject()
    {
        Ask("if-changed", "src/Engine/Part/Clock.cs").Text.Should().Contain("module: src/Engine/Part (engine)").And.Contain("run tests/Engine.Tests");
    }

    [Fact]
    public void IfChanged_ALinkedSource_AndASharedBuildFile_NameWhoReadsThem()
    {
        Ask("if-changed", "tests/Shared/Helper.cs").Text.Should().Contain("compiled_also_by: tests/Engine.Tests").And.Contain("run tests/Engine.Tests");
        Ask("if-changed", "src/Directory.Build.props").Text.Should().Contain("read_by_the_build_of: src/Bridge, src/Engine, src/Face")
            .And.Contain("run tests/Engine.Tests");
    }

    [Fact]
    public void IfChanged_WhatIsGoneOrBelongsToNobody_SaysSo()
    {
        (int exit, string text) = Ask("if-changed", "src/Engine/Gone.cs", "game.manifest.json");
        exit.Should().Be(0);
        text.Should().Contain("src/Engine/Gone.cs (not in the tree: removed, or mistyped)").And.Contain("module: src/Engine (engine)");
        text.Should().Contain("module: the map found no module that holds it");

        (exit, text) = Ask("if-changed", "game.manifest.json");
        exit.Should().Be(1);
        text.Should().Contain("answer: the map found neither a module that holds a path nor a project file that names it");
        Ask("if-changed", "MODULE.md").Exit.Should().Be(2);
    }

    [Fact]
    public void IfChanged_TellsTheTestsThatNameTheModuleFromThoseBehindOtherProjects()
    {
        using var tree = new ModuleTree();
        tree.Project("tests/Face.Tests", "<ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" />" +
            "<ProjectReference Include=\"..\\..\\src\\Face\\Face.csproj\" /></ItemGroup>");
        tree.Write("src/Face/World.cs", "namespace X;\n[Obsolete]\npublic sealed class World\n{\n    private class Hidden;\n    public enum Mood;\n}\n");
        tree.Write("tests/Engine.Tests/A.cs", "var w = new World();");
        tree.Write("tests/Engine.Tests/B.cs", "Mood m; // World");
        tree.Write("tests/Face.Smoke/C.cs", "World w;");
        tree.Write("tests/Face.Tests/D.cs", "Worlds w; Hidden h;");

        string text = tree.Ask("if-changed", "src/Face/World.cs").Text;

        text.Should().Contain("answer: run tests/Face.Tests, which name the module; reached through other projects: tests/Engine.Tests; " +
            "a text search finds a type of it, or its name, in tests/Engine.Tests (2 files), tests/Face.Smoke (1 file)\n");
        text.Should().Contain("tests_whose_files_name_a_type_of_the_file: tests/Engine.Tests (2 files), tests/Face.Smoke (1 file)");
        text.Should().Contain("by text: project files that name the path, and test files that name a type");
        tree.Ask("who-uses", "src/Face").Text.Should().Contain("name_it: tests/Face.Tests\n").And.Contain("reach_it_through_other_projects: tests/Engine.Tests\n");
    }

    [Fact]
    public void IfChanged_AHeader_FindsTheTestsThatNameAnEntryPoint()
    {
        using var tree = new ModuleTree();
        tree.Write("tests/Engine.Tests/A.cs", "df_open(1);");

        tree.Ask("if-changed", "native/Kernel/include/api.h").Text.Should().Contain("tests_whose_files_name_an_entry_point_of_the_file: tests/Engine.Tests (1 file)");
        tree.Ask("if-changed", "native/Kernel/include/queue.h").Text.Should().NotContain("tests_whose_files_name_");
    }

    [Fact]
    public void IfChanged_AFileOrDirectoryOutsideTheModules_IsLookedForInProjectFilesAndTests()
    {
        using var tree = new ModuleTree();
        tree.Write("assets/a.png", "x");
        tree.Project("tools/Pack", "<ItemGroup><None Include=\"..\\..\\game.manifest.json\" /><None Include=\"..\\..\\assets\\*.png\" /></ItemGroup>");
        tree.Project("tools/Other", string.Empty, "<Description>shows assets</Description>");
        tree.Write("tests/Engine.Tests/A.cs", "Read(\"game.manifest.json\");");

        (int exit, string text) = tree.Ask("if-changed", "game.manifest.json");
        exit.Should().Be(0);
        text.Should().Contain("named_in_project_files: tools/Pack/Pack.csproj").And.Contain("tests_whose_files_name_the_path: tests/Engine.Tests (1 file)");
        text.Should().Contain("tests that find their subject by a path they put together");

        (exit, text) = tree.Ask("if-changed", "assets");
        exit.Should().Be(0);
        text.Should().Contain("named_in_project_files: tools/Pack/Pack.csproj").And.Contain("answer: the map found no test project that leads there");
        tree.Ask("if-changed", "assets/a.png").Exit.Should().Be(1, "no project file names the file itself");
    }

    // --- references ---

    [Fact]
    public void References_ListsEveryProductProject_OrOneModuleWhole()
    {
        (int exit, string text) = Ask("references");
        exit.Should().Be(0);
        text.Should().Contain("- Engine (engine): Bridge when Bridge=true, Face\n").And.Contain("- Plain (mod): no project\n");
        text.Should().Contain("shows_internals_to: Face: Engine\n").And.Contain("is_built_before: Tool: Core\n");
        text.Should().Contain("analyzes: Rules: Bridge, Engine, Face\n").And.NotContain("tests/Engine.Tests");

        Ask("references", "Engine.Tests").Text.Should().Contain("build_order_only: mods/Core, tests/Fixture.Mod");
        Ask("references", "Engin").Exit.Should().Be(1);
    }

    // --- the command ---

    [Theory]
    [InlineData]
    [InlineData("who-does")]
    [InlineData("who-does", "...")]
    [InlineData("who-uses", "a", "b")]
    [InlineData("tests-for", "a")]
    public void WrongUse_IsExitTwo_AndNamesTheQuestions(params string[] words)
    {
        (int exit, string text) = Ask(words);

        exit.Should().Be(2);
        text.Should().Contain("map who-does").And.Contain("map if-changed");
    }

    [Fact]
    public void WrongUse_AnUnknownOption_IsNoWordToLookFor()
    {
        (int exit, string text) = Ask("who-does", "graph", "--jsn");

        exit.Should().Be(2);
        text.Should().Contain("--jsn is no option of map");
    }

    [Fact]
    public void Json_CarriesTheSameFields()
    {
        (int exit, string text) = Ask("who-does", "graph", "--json");
        using JsonDocument json = JsonDocument.Parse(text);

        exit.Should().Be(0);
        json.RootElement.GetProperty("same_object_other_act")[0].GetProperty("graph.sort").GetString().Should().StartWith("native/Kernel -- ");
        json.RootElement.GetProperty("searched").GetArrayLength().Should().BePositive();
        json.RootElement.GetProperty("not_known").GetArrayLength().Should().BePositive();
    }

    [Theory]
    [InlineData("who-does", "graph")]
    [InlineData("who-does", "nothing-like-it")]
    [InlineData("who-uses", "kernel-abi")]
    [InlineData("who-uses", "queue-form")]
    [InlineData("who-uses", "src/Face")]
    [InlineData("who-uses", "df_open")]
    [InlineData("who-uses", "nothing-like-it")]
    [InlineData("if-changed", "src/Engine/Order.cs")]
    [InlineData("if-changed", "nothing/like/it.cs")]
    [InlineData("references", "src/Face")]
    [InlineData("references", "nothing-like-it")]
    public void EveryAnswer_SaysWhatWasSearched(string question, string about)
    {
        Ask(question, about).Text.Should().Contain("\nsearched:").And.Contain("\nanswer:");
    }

    [Fact]
    public void AMapWithAGap_SaysSoInEveryAnswer()
    {
        using var tree = new ModuleTree();
        tree.Replace("src/Bridge/Bridge.csproj", "Engine.csproj", "Gone.csproj");

        tree.Ask("who-uses", "src/Engine").Text.Should().Contain("the_map_itself_is_wrong_here:").And.Contain("the map has a gap");
    }

    [Fact]
    public void ARootWithoutAVocabulary_HasNoMap()
    {
        using var root = new TempRoot();

        GovernanceCli.Map(new[] { "map", "who-does", "x", "--repo", root.Path }, TextWriter.Null).Should().Be(2);
    }
}
