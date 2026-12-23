using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// The hot-reload rewrite of a vanilla mod's manifest (MOD_OS_ARCHITECTURE section 9.7,
/// hot-reload-disabled mods), end to end: a child <c>dotnet build</c> of
/// <c>Fixture.VanillaMod_HotReloadOverride</c>. Release sets the output manifest's
/// <c>hotReload</c> to false, Debug does not, and neither touches the source manifest.
/// </summary>
public sealed class M74BuildPipelineTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task BuildRelease_VanillaModFixture_RewritesOutputManifest_PreservesSource()
    {
        FixturePaths paths = FixturePaths.Resolve();
        string sourceBefore = File.ReadAllText(paths.SourceManifest);

        BoundedChildProcess.Result build = await RunDotnetBuild(paths.FixtureCsproj, configuration: "Release");

        build.ExitCode.Should().Be(
            0,
            $"`dotnet build -c Release` against the vanilla-mod fixture must succeed.\n"
            + $"stdout:\n{build.Stdout}\nstderr:\n{build.Stderr}");

        File.ReadAllText(paths.SourceManifest).Should().Be(
            sourceBefore,
            "the rewriter must NEVER touch the source manifest: "
            + "git diff between dev and shipped builds to be empty for source");
        ReadHotReload(paths.SourceManifest).Should().BeTrue(
            "the source manifest's hotReload must remain true so dev still gets "
            + "free hot-reload testing of vanilla mods");

        string outputManifest = paths.ReleaseOutputManifest;
        File.Exists(outputManifest).Should().BeTrue(
            $"the Release build must deploy mod.manifest.json into bin: {outputManifest}");
        ReadHotReload(outputManifest).Should().BeFalse(
            "the build-pipeline override (mods/Directory.Build.targets) must "
            + "rewrite the bin manifest's hotReload to false on Release builds");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task BuildDebug_VanillaModFixture_DoesNotRewriteOutputManifest()
    {
        FixturePaths paths = FixturePaths.Resolve();
        string sourceBefore = File.ReadAllText(paths.SourceManifest);

        BoundedChildProcess.Result build = await RunDotnetBuild(paths.FixtureCsproj, configuration: "Debug");

        build.ExitCode.Should().Be(
            0,
            $"`dotnet build -c Debug` against the vanilla-mod fixture must succeed.\n"
            + $"stdout:\n{build.Stdout}\nstderr:\n{build.Stderr}");

        File.ReadAllText(paths.SourceManifest).Should().Be(
            sourceBefore,
            "the source manifest must remain unchanged regardless of configuration");
        ReadHotReload(paths.SourceManifest).Should().BeTrue();

        string outputManifest = paths.DebugOutputManifest;
        File.Exists(outputManifest).Should().BeTrue(
            $"the Debug build must still deploy mod.manifest.json into bin (the "
            + $"CopyToOutputDirectory ItemGroup is gated on IsVanillaMod, not on "
            + $"Configuration); only the rewriter target is configuration-"
            + $"conditional: {outputManifest}");
        ReadHotReload(outputManifest).Should().BeTrue(
            "the rewriter target is gated on $(Configuration)=='Release', so a "
            + "Debug build must leave the bin manifest at hotReload: true to "
            + "preserve dev-time hot-reload testing");
    }

    private static bool ReadHotReload(string path)
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.GetProperty("hotReload").GetBoolean();
    }

    private static Task<BoundedChildProcess.Result> RunDotnetBuild(string csproj, string configuration)
    {
        ProcessStartInfo info = new()
        {
            FileName = "dotnet",
            CreateNoWindow = true,
        };
        info.ArgumentList.Add("build");
        info.ArgumentList.Add("-c");
        info.ArgumentList.Add(configuration);
        info.ArgumentList.Add("--nologo");
        // No build node or compiler server may outlive the child: it would inherit the pipes.
        info.ArgumentList.Add("-nodeReuse:false");
        info.ArgumentList.Add("-p:UseSharedCompilation=false");
        info.ArgumentList.Add(csproj);
        info.Environment["MSBUILDDISABLENODEREUSE"] = "1";

        return BoundedChildProcess.RunAsync(
            info, exitLimit: TimeSpan.FromSeconds(180), flushLimit: TimeSpan.FromSeconds(10));
    }

    private readonly record struct FixturePaths(
        string FixtureCsproj,
        string SourceManifest,
        string DebugOutputManifest,
        string ReleaseOutputManifest)
    {
        public static FixturePaths Resolve()
        {
            string repoRoot = FindRepoRoot();
            string fixtureDir = Path.Combine(
                repoRoot, "tests", "Fixture.VanillaMod_HotReloadOverride");
            return new FixturePaths(
                FixtureCsproj: Path.Combine(fixtureDir, "Fixture.VanillaMod_HotReloadOverride.csproj"),
                SourceManifest: Path.Combine(fixtureDir, "mod.manifest.json"),
                DebugOutputManifest: Path.Combine(fixtureDir, "bin", "Debug", "net10.0", "mod.manifest.json"),
                ReleaseOutputManifest: Path.Combine(fixtureDir, "bin", "Release", "net10.0", "mod.manifest.json"));
        }

        private static string FindRepoRoot()
        {
            // The solution file marks the repository root wherever bin/ is.
            DirectoryInfo? dir = new(AppContext.BaseDirectory);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "DualFrontier.sln")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new InvalidOperationException(
                $"Could not locate DualFrontier.sln walking up from {AppContext.BaseDirectory}");
        }
    }
}
