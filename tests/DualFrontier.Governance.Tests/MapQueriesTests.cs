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
    [InlineData("graph.sort", "found_by: name")]
    [InlineData("graph", "found_by: name")]
    [InlineData("sort", "found_by: name")]
    [InlineData("Topological-Sort", "found_by: name")]
    [InlineData("topolog", "found_by: a part of a name")]
    [InlineData("phases", "found_by: a word of its sentence")]
    public void WhoDoes_FindsByNameByOtherNameByPartAndBySentence(string word, string by)
    {
        (int exit, string text) = Ask("who-does", word);

        exit.Should().Be(0);
        text.Should().Contain("answer: graph.sort: native/Kernel, written again in 1 more").And.Contain(by);
        text.Should().Contain("src/Engine -- One linear order, not phases");
    }

    [Fact]
    public void WhoDoes_TakesSeveralWordsAsOne()
    {
        Ask("who-does", "topological", "sort").Exit.Should().Be(0);
    }

    [Fact]
    public void WhoDoes_ShowsTheFilesOfThePattern_AndLeavesTestsOut()
    {
        (_, string text) = Ask("who-does", "graph");

        text.Should().Contain("pattern_found_in: native/Kernel/src/graph.cpp, src/Engine/Order.cs");
        text.Should().Contain("in cs, cpp files, tests left out");
    }

    [Fact]
    public void WhoDoes_SaysWhenThereWasNoPatternToSearchBy()
    {
        Ask("who-does", "run").Text.Should().Contain("'run' has no pattern, so the code was not searched");
    }

    [Fact]
    public void WhoDoes_AnUnknownWord_IsNoProof_AndGetsTheNearestAndTheSilentModules()
    {
        (int exit, string text) = Ask("who-does", "wrold");

        exit.Should().Be(1);
        text.Should().Contain("no proof that nobody does").And.Contain("nearest_known: world");
        text.Should().Contain("have no block: mods/Core, mods/Plain, src/Bridge, src/Engine/Part, tools/Rules");
    }

    [Fact]
    public void WhoDoes_AnUnknownWord_PointsAtFilesStatesAndContractsThatBearIt()
    {
        Ask("who-does", "clock").Text.Should().Contain("file src/Engine/Part/Clock.cs");
        Ask("who-does", "manifest").Text.Should().Contain("contract mod-manifest (map who-uses mod-manifest)");
        Ask("who-does", "system graph").Text.Should().Contain("state system-graph, held by native/Kernel, rule one-caller");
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
    public void WhoUses_AContractWithoutAKnownUser_IsNotAnswered()
    {
        (int exit, string text) = Ask("who-uses", "queue-form");

        exit.Should().Be(1);
        text.Should().Contain("no module says that it does").And.Contain("not_known:");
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
        text.Should().Contain("no project of the tree references it").And.Contain("loaded or a program that is started at run time");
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
        text.Should().Contain("nearest_known: kernel-abi").And.Contain("have no block: mods/Core");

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
        text.Should().Contain("holds: system-graph (one-caller)").And.Contain("tests_of_the_other_parties:");
        text.Should().Contain("started_by_hand: tests/Face.Smoke").And.Contain("whether a contract really changed");
    }

    [Fact]
    public void IfChanged_AContract_CallsForTheTestsOfItsParties_ThoughNoneNamesTheModule()
    {
        using var tree = new ModuleTree();
        tree.Project("tests/Face.Tests", "<ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" />" +
            "<ProjectReference Include=\"..\\..\\src\\Face\\Face.csproj\" /></ItemGroup>");

        tree.Ask("if-changed", "native/Kernel/include/api.h").Text.Should().Contain("answer: run tests/Face.Tests\n");
        tree.Ask("if-changed", "native/Kernel/src/graph.cpp").Text.Should().Contain("answer: run tests/Face.Tests\n");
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
        text.Should().Contain("module: none; the map does not know who reads it");

        Ask("if-changed", "game.manifest.json").Exit.Should().Be(1);
        Ask("if-changed", "MODULE.md").Exit.Should().Be(2);
    }

    // --- references ---

    [Fact]
    public void References_ListsEveryProductProject_OrOneModuleWhole()
    {
        (int exit, string text) = Ask("references");
        exit.Should().Be(0);
        text.Should().Contain("module: src/Engine (engine)\n    references: Bridge when Bridge=true, Face\n    analyzed_by: Rules");
        text.Should().Contain("module: mods/Plain (mod)\n    references: nothing").And.NotContain("tests/Engine.Tests");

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
        json.RootElement.GetProperty("capabilities")[0].GetProperty("capability").GetString().Should().Be("graph.sort");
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
