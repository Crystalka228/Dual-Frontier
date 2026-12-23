using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.DevBridge.Tests.Absence;

/// <summary>
/// The MSBuild property alone decides whether the Launcher and the Application name the bridge. MSBuild
/// evaluates the projects and builds nothing, so both answers are seen in every kind of build.
/// </summary>
public sealed class ProjectEvaluationTests
{
    private const string Launcher = "DualFrontier.Launcher";
    private const string Application = "DualFrontier.Application";

    [Theory]
    [InlineData(Launcher, "")]
    [InlineData(Launcher, "-p:DevBridge=false")]
    [InlineData(Application, "")]
    public async Task WithoutTheProperty_TheProjectDoesNotNameTheBridge(string project, string property)
    {
        List<string> named = await EvaluateAsync(project, property);

        named.Should().Contain("DualFrontier.Analyzers.csproj", "the evaluation must have answered")
            .And.NotContain(name => name.Contains("DevBridge", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task WithTheProperty_TheLauncherReferencesAndCompilesTheBridge()
    {
        List<string> named = await EvaluateAsync(Launcher, "-p:DevBridge=true");

        named.Should().Contain(["DualFrontier.DevBridge.csproj", "LauncherDevBridge.cs", "DF_DEVBRIDGE"]);
    }

    [Theory]
    [InlineData("-p:DevBridge=true", true)]
    [InlineData("", false)]
    public async Task TheLauncherCarriesTheBridgeLibrary_ByThePropertyAlone(string property, bool carries)
    {
        // Not by what lies on the disk: with only the bridge library built, a bridge build has to take it.
        JsonElement evaluated = await EvaluateToJsonAsync(Launcher, property, "-getItem:None", "-getProperty:Configuration");

        List<string> carried = evaluated.GetProperty("Items").GetProperty("None").EnumerateArray()
            .Select(item => item.GetProperty("Identity").GetString()!)
            .Where(path => path.EndsWith("build-devbridge/DualFrontier.Core.Native.so", StringComparison.Ordinal))
            .ToList();
        carried.Should().HaveCount(carries ? 1 : 0);
    }

    /// <summary>
    /// What the project refers to, compiles, trusts and defines. Names without their directories: the
    /// repository may lie in a directory that is named after the bridge.
    /// </summary>
    private static async Task<List<string>> EvaluateAsync(string project, string property)
    {
        JsonElement evaluated = await EvaluateToJsonAsync(
            project, property, "-getItem:ProjectReference", "-getItem:Compile", "-getItem:InternalsVisibleTo",
            "-getProperty:DefineConstants");
        var names = new List<string>();
        foreach (JsonProperty items in evaluated.GetProperty("Items").EnumerateObject())
        {
            foreach (JsonElement item in items.Value.EnumerateArray())
                names.Add(Path.GetFileName(item.GetProperty("Identity").GetString()!));
        }
        names.AddRange(evaluated.GetProperty("Properties").GetProperty("DefineConstants").GetString()!.Split(';'));
        return names;
    }

    private static async Task<JsonElement> EvaluateToJsonAsync(string project, string property, params string[] questions)
    {
        ProcessStartInfo info = DotnetHost.Command(
            ["msbuild", project + ".csproj", .. questions, .. property.Length > 0 ? [property] : Array.Empty<string>()]);
        info.WorkingDirectory = Path.Combine(Repository.Root, "src", project);

        // Seconds of work; the limits only stop a hang.
        BoundedChildProcess.Result evaluation = await BoundedChildProcess.RunAsync(
            info, exitLimit: TimeSpan.FromMinutes(5), flushLimit: TimeSpan.FromSeconds(10));
        evaluation.ExitCode.Should().Be(0, "{0}{1}", evaluation.Stderr, evaluation.Stdout);

        return JsonDocument.Parse(evaluation.Stdout).RootElement;
    }
}
