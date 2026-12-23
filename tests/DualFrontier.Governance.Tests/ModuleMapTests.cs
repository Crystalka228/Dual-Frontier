using DualFrontier.Governance;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Governance.Tests;

/// <summary>What is derived from project files, headers, import declarations and manifests, and how it is written down.</summary>
public sealed class ModuleMapTests
{
    private static ModuleMap Derive()
    {
        using var tree = new ModuleTree();
        return tree.Derive();
    }

    [Fact]
    public void Modules_AreProjects_TheKernel_AndDocumentedDirectoriesInsideThem()
    {
        Derive().Modules.Select(m => $"{m.Path} {m.Kind}").Should().Equal(
            "mods/Core mod", "mods/Plain mod", "native/Kernel engine", "src/Bridge undeclared", "src/Engine engine", "src/Engine/Part engine",
            "src/Face engine", "tests/Engine.Tests test", "tests/Face.Smoke test", "tests/Fixture.Mod fixture",
            "tools/Front tool", "tools/Rules tool", "tools/Tool tool");
    }

    [Fact]
    public void ADirectoryOutsideEveryProject_IsAModuleOnlyWithABlock()
    {
        using var tree = new ModuleTree();
        tree.Write("tools/config/MODULE.md", ModuleTree.Doc("F-CONFIG", string.Empty));
        tree.Derive().At("tools/config").Should().BeNull();

        tree.Write("tools/config/MODULE.md", ModuleTree.Doc("F-CONFIG", "module:\n  can:\n    run.store: x\n"));
        tree.Derive().At("tools/config").Should().NotBeNull();
    }

    [Theory]
    [InlineData("src/Engine/Order.cs", "src/Engine")]
    [InlineData("src/Engine/Part/Deep/New.cs", "src/Engine/Part")]
    [InlineData("native/Kernel/include/api.h", "native/Kernel")]
    [InlineData("src/EngineOther/X.cs", null)]
    [InlineData("docs/X.md", null)]
    public void Of_IsTheInnermostModule(string path, string? module)
    {
        Derive().Of(path)?.Path.Should().Be(module);
        (Derive().Of(path) is null).Should().Be(module is null);
    }

    [Fact]
    public void References_TellCodeFromBuildOrderAndAnalyzer_AndKeepTheCommandLineCondition()
    {
        ModuleMap map = Derive();

        map.At("src/Engine")!.References.Should().Equal(
            new ModuleReference("src/Bridge", ReferenceKind.Real, "Bridge=true"),
            new ModuleReference("src/Face", ReferenceKind.Real, null),
            new ModuleReference("tools/Rules", ReferenceKind.Analyzer, null));
        map.At("tests/Engine.Tests")!.References.Should().Equal(
            new ModuleReference("mods/Core", ReferenceKind.BuildOrder, null),
            new ModuleReference("src/Engine", ReferenceKind.Real, null),
            new ModuleReference("tests/Fixture.Mod", ReferenceKind.BuildOrder, null));
    }

    [Fact]
    public void AnImportWrittenFromTheProject_BringsItsReferences_AndOneThatLeadsNowhereIsSaid()
    {
        using var tree = new ModuleTree();
        tree.Write("tests/Fixture.Mod/Fixture.Mod.csproj",
            "<Project><PropertyGroup><IsVanilla>true</IsVanilla></PropertyGroup><Import Project=\"..\\..\\mods\\Directory.Build.targets\" /></Project>");
        tree.Derive().At("tests/Fixture.Mod")!.References.Should().Equal(new ModuleReference("tools/Tool", ReferenceKind.BuildOrder, null));
        tree.Ask("if-changed", "mods/Directory.Build.targets").Text.Should().Contain("read_by_the_build_of: mods/Core, mods/Plain, tests/Fixture.Mod");

        tree.Replace("tests/Fixture.Mod/Fixture.Mod.csproj", "Directory.Build.targets", "Gone.targets");
        tree.Derive().At("tests/Fixture.Mod")!.Project!.Unread.Should().ContainSingle()
            .Which.Should().Be("Import '..\\..\\mods\\Gone.targets' of tests/Fixture.Mod/Fixture.Mod.csproj leads to no file of the tree");
    }

    [Fact]
    public void AConditionOnAProjectProperty_IsDecided()
    {
        ModuleMap map = Derive();

        map.At("mods/Core")!.References.Select(r => r.Target).Should().Equal("src/Engine", "tools/Tool");
        map.At("mods/Plain")!.References.Should().BeEmpty();
    }

    [Fact]
    public void OneProjectFile_GivesFriendsPackagesNameAndLinkedSources()
    {
        ModuleMap map = Derive();

        map.At("src/Engine")!.Name.Should().Be("Demo.Engine");
        map.At("src/Face")!.Name.Should().Be("Face");
        map.At("src/Face")!.Project!.Friends.Should().Equal("Demo.Engine");
        map.At("tools/Rules")!.Project!.Packages.Should().Equal("Analysis");
        map.At("tests/Engine.Tests")!.Project!.LinkedSources.Should().Equal("tests/Shared/Helper.cs");
        map.At("src/Face")!.Project!.ReadFiles.Should().Equal("Directory.Build.props", "src/Directory.Build.props", "src/Face/Face.csproj");
    }

    [Fact]
    public void TestProjects_AreFoundFromTheirReferences()
    {
        ModuleMap map = Derive();

        map.At("src/Engine")!.TestedBy.Should().Equal("tests/Engine.Tests");
        map.At("mods/Core")!.TestedBy.Should().Equal("tests/Engine.Tests");
        map.At("src/Face")!.TestedBy.Should().Equal("tests/Face.Smoke");
        map.At("tests/Engine.Tests")!.RunsByTestCommand.Should().BeTrue();
        map.At("tests/Face.Smoke")!.RunsByTestCommand.Should().BeFalse();
    }

    [Fact]
    public void RootMods_AreFoundByTheIdOfTheirManifest()
    {
        ModuleMap map = Derive();

        map.At("mods/Core")!.RootMod.Should().BeTrue();
        map.At("mods/Plain")!.RootMod.Should().BeFalse();
    }

    [Fact]
    public void CAbi_IsReadFromDeclarationsOnBothSides()
    {
        ModuleMap map = Derive();

        map.EntryPoints.Keys.Should().BeEquivalentTo("df_abi_version", "df_open", "df_queue_save");
        map.At("native/Kernel")!.Exports.Should().Equal("native/Kernel/include/api.h", "native/Kernel/include/queue.h");
        map.At("src/Face")!.Imports.Should().ContainKey("native/Kernel").WhoseValue.Should().Equal("src/Face/Calls.cs");
    }

    [Theory]
    [InlineData("    [DllImport(Name, CallingConvention = CallingConvention.Cdecl)]\n    internal static extern unsafe void df_a(void* x);", "df_a")]
    [InlineData("[LibraryImport(\"x\", EntryPoint = \"df_b\")] static partial int Other();", "df_b")]
    [InlineData("[DllImport(Name)]\n[return: MarshalAs(UnmanagedType.I1)]\nstatic extern bool df_c(int a);", "df_c")]
    [InlineData("// [DllImport(Name)] static extern int df_d();", null)]
    [InlineData("const string code = \"\"\"\n    [DllImport(Name)]\n    static extern int df_e();\n    \"\"\";", null)]
    public void Imports_AreDeclarationsAndNotTexts(string code, string? entry)
    {
        CAbi.Imports(code).Should().Equal(entry is null ? Array.Empty<string>() : new[] { entry });
    }

    [Fact]
    public void Contracts_CarryVersionHeadersMirrorsAndUsers()
    {
        ModuleMap map = Derive();
        Contract abi = map.Contracts.Single(c => c.Name == "kernel-abi");

        map.Contracts.Select(c => c.Name).Should().Equal("kernel-abi", "mod-manifest", "queue-form");
        abi.Place.Version.Should().Be("1.4");
        abi.Headers.Should().Equal("native/Kernel/include/api.h", "native/Kernel/include/queue.h");
        abi.Mirrors.Should().ContainSingle().Which.Place.Version.Should().Be("1");
        abi.UsedBy.Should().Equal("src/Face");
        map.Contracts.Single(c => c.Name == "queue-form").UsedBy.Should().BeEmpty("nobody imports an entry point of its header");
        map.Contracts.Single(c => c.Name == "mod-manifest").UsedBy.Should().Equal("tools/Tool");
    }

    [Theory]
    [InlineData("#define QUEUE_FORM 7u", "7")]
    [InlineData("public const string QUEUE_FORM = \"3.1\";", "3.1")]
    [InlineData("static readonly Version QUEUE_FORM = new(2, 2, 0);", "2.2.0")]
    [InlineData("static readonly Version QUEUE_FORM = new Version(2, 0);", "2.0")]
    [InlineData("const uint QUEUE_FORM = 12;", "12")]
    [InlineData("#define QUEUE_FORMAT 7u", null)]
    [InlineData("// QUEUE_FORM 1 was the first\n#define QUEUE_FORM 2", "2")]
    [InlineData("/*\n * #define QUEUE_FORM 1\n */\n#define QUEUE_FORM 2", "2")]
    [InlineData("int a; // QUEUE_FORM = 1\nconst int QUEUE_FORM = 2;", "2")]
    [InlineData("write(QUEUE_FORM, 4); if (x != QUEUE_FORM) return 0;\n#define QUEUE_FORM 2", "2")]
    [InlineData("// #define QUEUE_FORM 1", null)]
    public void Version_IsReadAtTheNamedConstant(string code, string? version)
    {
        using var tree = new ModuleTree();
        tree.Write("native/Kernel/include/queue.h", code + "\n");

        tree.Derive().Contracts.Single(c => c.Name == "queue-form").Place.Version.Should().Be(version);
    }

    [Fact]
    public void WrittenMap_IsByteStable_AndHoldsNoLineNumberOrDate()
    {
        using var tree = new ModuleTree();
        string first = ModuleMapFile.Render(tree.Derive());

        ModuleMapFile.Render(tree.Derive()).Should().Be(first);
        first.Should().NotContain("\r").And.NotMatchRegex(@"\d{4}-\d{2}-\d{2}").And.NotMatchRegex(@"\.(cs|h):\d");
        first.Should().Contain("modules:").And.Contain("contracts:").And.Contain("resources:").And.Contain("rule: one-caller");
    }

    [Fact]
    public void WrittenMap_StaysTheSame_WhenCodeChangesThatSaysNothingAboutModules()
    {
        using var tree = new ModuleTree();
        string before = ModuleMapFile.Render(tree.Derive());

        tree.Write("src/Engine/Another.cs", "class Another;\n");
        tree.Write("src/Engine/Order.cs", "\n\n\nint inDegree = 0;\n");
        ModuleMapFile.Render(tree.Derive()).Should().Be(before);

        tree.Project("src/Face", string.Empty);
        ModuleMapFile.Render(tree.Derive()).Should().NotBe(before);
    }

    [Fact]
    public void Sync_WritesTheMap_AndTheRegisterLeavesTheBlockOut()
    {
        using var tree = new ModuleTree();
        string map = Path.Combine(tree.Path, ModuleTree.Map);
        string expected = File.ReadAllText(map);
        File.WriteAllText(map, "modules: []\n");
        RegisterSync.Sync(tree.Path, armed: false, "2.0", TextWriter.Null).Should().Be(1, "the list is longer than the written map knows");

        File.Delete(map);
        RegisterSync.Sync(tree.Path, armed: false, "2.0", TextWriter.Null).Should().Be(0);
        File.ReadAllText(map).Should().Be(expected);
        string register = File.ReadAllText(RepoPaths.RegisterPath(tree.Path));
        register.Should().Contain("DOC-F-FACE").And.NotContain("Opens a world of the kernel").And.NotContain("mirrors:");
    }

    [Fact]
    public void Validate_FailsOnAWrittenMapThatIsNotWhatTheTreeGives()
    {
        using var tree = new ModuleTree();
        RegisterSync.Validate(tree.Path, armed: true, TextWriter.Null).Should().Be(0);

        tree.Project("src/Face", string.Empty, "<ModuleKind>engine</ModuleKind>");
        var output = new StringWriter();
        RegisterSync.Validate(tree.Path, armed: true, output).Should().Be(1);
        output.ToString().Should().Contain($"[G-MODULE] {ModuleTree.Map}: is not what the tree gives; run sync");

        tree.Delete(ModuleTree.Map);
        RegisterSync.Validate(tree.Path, armed: true, TextWriter.Null).Should().Be(1);
    }
}
