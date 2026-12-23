using System;
using System.Collections;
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
        var info = new ProcessStartInfo(DotnetHost())
        {
            WorkingDirectory = Path.Combine(RepositoryFiles.Root, "src", project),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        info.ArgumentList.Add("msbuild");
        info.ArgumentList.Add(project + ".csproj");
        foreach (string question in questions)
            info.ArgumentList.Add(question);
        if (property.Length > 0)
            info.ArgumentList.Add(property);

        // `dotnet test` leaves settings of its own MSBuild behind, a DevBridge from the caller's
        // environment would be read as the property, and a node that stays would hold the pipes open.
        foreach (DictionaryEntry variable in Environment.GetEnvironmentVariables())
        {
            string name = (string)variable.Key;
            if (name.StartsWith("MSBUILD", StringComparison.OrdinalIgnoreCase)
                || name.Equals("DevBridge", StringComparison.OrdinalIgnoreCase))
            {
                info.Environment.Remove(name);
            }
        }
        info.Environment["MSBUILDDISABLENODEREUSE"] = "1";

        using Process process = Process.Start(info)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> errors = process.StandardError.ReadToEndAsync();
        try
        {
            // Seconds of work; the limit only stops a hang.
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(5));
        }
        catch (TimeoutException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
        process.ExitCode.Should().Be(0, await errors + await output);

        return JsonDocument.Parse(await output).RootElement;
    }

    private static string DotnetHost()
        => Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet"
            ? Environment.ProcessPath!
            : Path.Combine(Environment.GetEnvironmentVariable("DOTNET_ROOT") ?? "", "dotnet");
}
