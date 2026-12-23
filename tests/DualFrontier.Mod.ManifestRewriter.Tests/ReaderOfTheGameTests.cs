using System;
using System.IO;
using System.Text.Json;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Mod.ManifestRewriter.Tests;

/// <summary>
/// A manifest that the game accepts must pass the Release build, and a <c>hotReload</c> that the game reads
/// as true must not survive it (MOD_OS_ARCHITECTURE sections 2.2, field reference, and 9.7,
/// hot-reload-disabled mods).
/// </summary>
public sealed class ReaderOfTheGameTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("df-manifest-rewriter-tests-");

    public void Dispose() => _directory.Delete(recursive: true);

    [Theory]
    [InlineData("""{ "id": "a.b", /* a block */ "hotReload": true } // a line""")]
    [InlineData("""{ "id": "a.b", "hotReload": true, }""")]
    [InlineData("""{ "id": "a.b", "HotReload": true }""")]
    [InlineData("""{ "id": "a.b", "HOTRELOAD": true, "hotReload": false }""")]
    public void AManifestWithATrueHotReload_LosesIt(string manifest)
    {
        (ManifestRewriter.Result result, string after) = Rewrite(manifest);

        result.Should().Be(ManifestRewriter.Result.Rewritten);
        using JsonDocument document = JsonDocument.Parse(after);
        foreach (JsonProperty field in document.RootElement.EnumerateObject())
        {
            if (field.Name != "id")
                field.Value.GetBoolean().Should().BeFalse();
        }
        document.RootElement.GetProperty("id").GetString().Should().Be("a.b");
    }

    [Theory]
    [InlineData("""{ "HotReload": false, }""", ManifestRewriter.Result.AlreadyFalse)]
    [InlineData("""{ "hotReload": null }""", ManifestRewriter.Result.AlreadyFalse)]
    [InlineData("""{ "id": "a.b", }""", ManifestRewriter.Result.FieldAbsent)]
    [InlineData("""{ "hotReload": "true" }""", ManifestRewriter.Result.ParseError)]
    [InlineData("""[ "hotReload" ]""", ManifestRewriter.Result.ParseError)]
    public void AnyOtherManifest_StaysAsItIs(string manifest, ManifestRewriter.Result expected)
    {
        (ManifestRewriter.Result result, string after) = Rewrite(manifest);

        result.Should().Be(expected);
        after.Should().Be(manifest);
    }

    private (ManifestRewriter.Result Result, string After) Rewrite(string manifest)
    {
        string path = Path.Combine(_directory.FullName, "mod.manifest.json");
        File.WriteAllText(path, manifest);
        return (ManifestRewriter.Rewrite(path), File.ReadAllText(path));
    }
}
