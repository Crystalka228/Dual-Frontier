using System;
using System.Linq;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Analyzers.Tests;

/// <summary>
/// The folders of a user are named in one place of <c>src</c>. Everything else gets a folder handed in, so that a
/// test can hand in its own and no run of the suite reads or writes the home of the person at the machine.
/// </summary>
public sealed class HomeOfTheUserMetaTests
{
    private const string Place = "src/DualFrontier.Application/Settings/SettingsPlace.cs";

    private static readonly Regex UserFolder = new(@"XDG_CONFIG_HOME|APPDATA|\bSpecialFolder\b|\bGetFolderPath\b");

    // The bare word names a key of the keyboard too, so it counts only in a file that reads the environment.
    private static readonly Regex Home = new("\"HOME\"|%HOME%");

    private static readonly Regex EnvironmentRead =
        new(@"\bGetEnvironmentVariables?\b|\bExpandEnvironmentVariables\b|\benvironment\s*\(");

    [Fact]
    public void OnlyTheSettingsPlace_NamesTheFoldersOfAUser()
        => RepoTree.TrackedCsFiles("src")
            .Where(file => NamesAUserFolder(RepoTree.Read(file)))
            .Should().Equal(Place);

    [Theory]
    [InlineData("string? folder = Environment.GetEnvironmentVariable(\"XDG_CONFIG_HOME\");", true)]
    [InlineData("var folder = read(\"LOCALAPPDATA\");", true)]
    [InlineData("Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)", true)]
    [InlineData("string? home = Environment.GetEnvironmentVariable(\"HOME\");", true)]
    [InlineData("const string Name = \"HOME\";\nstring? home = Environment.GetEnvironmentVariable(Name);", true)]
    [InlineData("string? home = environment(\"HOME\");", true)]
    [InlineData("\"HOME\" => Key.Home,", false)]
    [InlineData("/// <summary>Under XDG_CONFIG_HOME.</summary>\n// GetFolderPath", false)]
    [InlineData("string? named = Environment.GetEnvironmentVariable(\"DISPLAY\");", false)]
    public void TheRule_SeesAUserFolder(string source, bool named)
        => NamesAUserFolder(source).Should().Be(named);

    // Comment lines name no folder to the program.
    private static bool NamesAUserFolder(string source)
    {
        string code = string.Join(
            "\n", source.Split('\n').Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
        return UserFolder.IsMatch(code) || (Home.IsMatch(code) && EnvironmentRead.IsMatch(code));
    }
}
