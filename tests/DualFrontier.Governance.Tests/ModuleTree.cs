using DualFrontier.Governance;

namespace DualFrontier.Governance.Tests;

/// <summary>
/// A small made-up project on disk that breaks no rule of G-MODULE: a kernel with two contracts, its
/// managed face, an engine that repeats one thing, a mod, a tool, a program covered by the tool and
/// a module without a block. A test changes one file and looks at what follows.
/// </summary>
internal sealed class ModuleTree : IDisposable
{
    public const string FaceDoc = "src/Face/MODULE.md";
    public const string KernelDoc = "native/Kernel/MODULE.md";
    public const string ToolDoc = "tools/Tool/MODULE.md";
    public const string Vocabulary = "docs/governance/CAPABILITIES.yaml";
    public const string Map = "docs/governance/MODULE_MAP.yaml";

    private readonly TempRoot _root = new();

    public string Path => _root.Path;

    public ModuleTree()
    {
        Write("game.manifest.json", "{ \"rootMods\": [\"demo.core\"] }");
        Write("Directory.Build.props", "<Project><PropertyGroup><Shared>x</Shared></PropertyGroup></Project>");
        Write("src/Directory.Build.props",
            "<Project><Import Project=\"$(MSBuildThisFileDirectory)..\\Directory.Build.props\" /><ItemGroup>" +
            "<ProjectReference Include=\"$(MSBuildThisFileDirectory)..\\tools\\Rules\\Rules.csproj\" OutputItemType=\"Analyzer\" ReferenceOutputAssembly=\"false\" />" +
            "</ItemGroup></Project>");
        Write("mods/Directory.Build.targets",
            "<Project><ItemGroup Condition=\"'$(IsVanilla)' == 'true'\">" +
            "<ProjectReference Include=\"$(MSBuildThisFileDirectory)..\\tools\\Tool\\Tool.csproj\" ReferenceOutputAssembly=\"false\" />" +
            "</ItemGroup></Project>");

        Write("native/Kernel/CMakeLists.txt", "project(Kernel)\n");
        Write("native/Kernel/include/api.h",
            "#define DF_API __attribute__((visibility(\"default\")))\n#define API_MAJOR 1\n#define API_MINOR 4u\n" +
            "DF_API int32_t df_abi_version(void);\n// DF_API in a sentence (no declaration)\nDF_API void*\n    df_open(int32_t a);\n");
        Write("native/Kernel/include/queue.h", "#define QUEUE_FORM 2u\nDF_API int32_t df_queue_save(void* to);\n");
        Write("native/Kernel/src/graph.cpp", "int in_degree = 0;\n");
        Write(KernelDoc, Doc("F-KERNEL", """
            module:
              can:
                graph.sort: Puts systems into phases
                world.store: Holds the entities
              provides:
                kernel-abi: include/api.h API_MAJOR API_MINOR
                queue-form: include/queue.h QUEUE_FORM
              holds:
                system-graph: {rule: one-caller, state: The registered systems}
            """));

        Project("src/Face", "<ItemGroup><InternalsVisibleTo Include=\"Demo.Engine\" /></ItemGroup>", "<ModuleKind>engine</ModuleKind>");
        Write("src/Face/Calls.cs",
            "[DllImport(Name)]\ninternal static extern int df_abi_version();\n" +
            "    [LibraryImport(Name, EntryPoint = \"df_open\")]\n    [return: MarshalAs(UnmanagedType.I1)]\n    // opens (once)\n    static partial nint Open(int a);\n" +
            "[DllImport(\"user32\")]\nstatic extern int SetTimer();\n");
        Write("src/Face/Version.cs", "private const int AbiMajor = 1;\n");
        Write(FaceDoc, Doc("F-FACE", """
            module:
              can:
                world.open: Opens a world of the kernel
              mirrors:
                kernel-abi: Version.cs AbiMajor
            """));

        Project("src/Engine",
            "<ItemGroup><ProjectReference Include=\"..\\Face\\Face.csproj\" /></ItemGroup>" +
            "<ItemGroup Condition=\"'$(Bridge)' == 'true'\"><ProjectReference Include=\"..\\Bridge\\Bridge.csproj\" /></ItemGroup>" +
            "<Target Name=\"X\"><ItemGroup><ProjectReference Include=\"..\\Gone\\Gone.csproj\" /></ItemGroup></Target>",
            "<AssemblyName>Demo.Engine</AssemblyName><ModuleKind>engine</ModuleKind>");
        Write("src/Engine/Order.cs", "int inDegree = 0;\n");
        Write("src/Engine/README.md", "# Engine\n" + Doc("F-ENGINE", """
            module:
              can:
                mod.load: Loads a mod
              provides:
                mod-manifest: none
              repeats:
                graph.sort: One linear order, not phases
            """, body: string.Empty));
        Write("src/Engine/Part/README.md", "# Part\n" + Doc("F-PART", string.Empty, body: string.Empty));
        Write("src/Engine/Part/Clock.cs", "class Clock;\n");
        Project("src/Bridge", "<ItemGroup><ProjectReference Include=\"..\\Engine\\Engine.csproj\" /></ItemGroup>");

        Project("mods/Core", "<ItemGroup><ProjectReference Include=\"..\\..\\src\\Engine\\Engine.csproj\" /></ItemGroup>", "<IsVanilla>true</IsVanilla>");
        Write("mods/Core/mod.manifest.json", "{ \"id\": \"demo.core\" /* the root mod */ }");
        Project("mods/Plain", string.Empty);

        Project("tools/Rules", "<ItemGroup><PackageReference Include=\"Analysis\" /></ItemGroup>");
        Project("tools/Tool", string.Empty);
        Project("tools/Front", "<ItemGroup><ProjectReference Include=\"..\\Tool\\Tool.csproj\" /></ItemGroup>");
        Write(ToolDoc, Doc("F-TOOL", """
            module:
              covers: [tools/Front]
              can:
                run.judge: Says whether a run ended as intended
              uses:
                src/Engine: Found on disk and started as a process
                mod-manifest: Reads the file by its name
            """));

        Project("tests/Engine.Tests",
            "<ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" />" +
            "<Compile Include=\"..\\Shared\\**\\*.cs\" LinkBase=\"Shared\" /><Compile Include=\"Own.cs\" />" +
            "<Used Include=\"..\\Fixture.Mod\\Fixture.Mod.csproj;..\\..\\mods\\Core\\Core.csproj\" />" +
            "<ProjectReference Include=\"..\\..\\src\\Engine\\Engine.csproj\" />" +
            "<ProjectReference Include=\"@(Used)\"><ReferenceOutputAssembly>false</ReferenceOutputAssembly></ProjectReference></ItemGroup>");
        Write("tests/Engine.Tests/Own.cs", "int inDegree = 0; // test code repeats nothing\n");
        Project("tests/Face.Smoke", "<ItemGroup><ProjectReference Include=\"..\\..\\src\\Face\\Face.csproj\" /></ItemGroup>");
        Project("tests/Fixture.Mod", string.Empty);
        Write("tests/Shared/Helper.cs", "class Helper;\n");

        Write(Vocabulary, """
            verbs: [judge, load, open, sort, store]
            objects:
              graph:
                is: Nodes in an order that keeps every edge
                also: [topological sort]
                trace: {pattern: '(?i)\bin_?degree\b', in: [cs, cpp]}
              mod: {is: A mod of the game, also: [plugin]}
              run: {is: One start of the game under a tool}
              world: {is: The entities of a session}
            without_block:
              - mods/Core
              - mods/Plain
              - src/Bridge
              - src/Engine/Part
              - tools/Rules
            """);
        Write(Map, ModuleMapFile.Render(Derive()));
    }

    /// <summary>A module document whose frontmatter ends with <paramref name="block"/>.</summary>
    public static string Doc(string id, string block, string body = "# A module\n") =>
        $"---\nregister_id: DOC-{id}\nproject: Dual Frontier\ncategory: F\ntier: 4\nlifecycle: Live\nowner: x\nversion: Live\n" +
        "first_authored: '2026-01-01'\nlast_modified: '2026-01-01'\ncontent_language: en\nnext_review_due: 'null'\n" +
        $"{block.TrimEnd()}\n---\n{body}";

    public void Write(string path, string content) => _root.Write(path, content);

    public void Project(string directory, string items, string properties = "") =>
        Write($"{directory}/{directory[(directory.LastIndexOf('/') + 1)..]}.csproj",
            $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup>{properties}</PropertyGroup>{items}</Project>");

    /// <summary>Replaces a text that has to stand in the file, so that a case cannot pass by changing nothing.</summary>
    public ModuleTree Replace(string path, string old, string replacement)
    {
        string text = File.ReadAllText(System.IO.Path.Combine(Path, path));
        if (!text.Contains(old, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"{path} does not hold '{old}'");
        }

        Write(path, text.Replace(old, replacement));
        return this;
    }

    public void Delete(string path) => File.Delete(System.IO.Path.Combine(Path, path));

    public IReadOnlyList<Frontmatter> Docs() => RegisterSync.LoadCorpus(Path).Docs;

    public ModuleMap Derive() => ModuleMap.Derive(Path, PathIndex.Walk(Path), Docs());

    /// <summary>What the gate says, what it only watches left out.</summary>
    public IReadOnlyList<Finding> Findings() =>
        ModuleGate.Run(Path, PathIndex.Walk(Path), Docs()).Findings.Where(f => f.Severity != Severity.Monitor).ToList();

    /// <summary>An answer of the command as it is typed.</summary>
    public (int Exit, string Text) Ask(params string[] words)
    {
        var output = new StringWriter();
        int exit = GovernanceCli.Map(new[] { "map" }.Concat(words).Concat(new[] { "--repo", Path }).ToArray(), output);
        return (exit, output.ToString());
    }

    public void Dispose() => _root.Dispose();
}
