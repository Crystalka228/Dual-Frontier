using System;
using System.IO;
using AwesomeAssertions;
using DualFrontier.DevBridge.Client.Engine;
using Xunit;

namespace DualFrontier.DevBridge.Client.Tests;

/// <summary>Which Launcher a start takes. Runs alone, because a test sets the variable that names one.</summary>
[CollectionDefinition(nameof(LauncherLocatorTests), DisableParallelization = true)]
[Collection(nameof(LauncherLocatorTests))]
public sealed class LauncherLocatorTests : IDisposable
{
    private readonly TempDirectory _repository = new();
    private readonly string? _named = Environment.GetEnvironmentVariable(LauncherLocator.Variable);

    public LauncherLocatorTests() => Environment.SetEnvironmentVariable(LauncherLocator.Variable, null);

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(LauncherLocator.Variable, _named);
        _repository.Dispose();
    }

    [Fact]
    public void WithoutABuild_ReleaseComesFirst()
    {
        string debug = Built("Debug");

        LauncherLocator.Find(null, _repository.Path).Should().Be(debug);

        string release = Built("Release");

        LauncherLocator.Find(null, _repository.Path).Should().Be(release);
        LauncherLocator.Find(null, _repository.Path, null).Should().Be(release);
    }

    [Theory]
    [InlineData("Debug", "Debug")]
    [InlineData("debug", "Debug")]
    [InlineData("RELEASE", "Release")]
    public void WithABuildNamed_OnlyThatOneIsLookedFor(string word, string configuration)
    {
        string other = configuration == "Debug" ? "Release" : "Debug";
        Built(other);

        LauncherLocator.Find(null, _repository.Path, word).Should().BeNull();

        string wanted = Built(configuration);

        LauncherLocator.Find(null, _repository.Path, word).Should().Be(wanted);
    }

    [Theory]
    [InlineData("profile")]
    [InlineData("")]
    public void AnotherWord_IsRefused(string word)
    {
        Built("Release");

        Action find = () => LauncherLocator.Find(null, _repository.Path, word);

        find.Should().Throw<UsageException>().WithMessage($"a build is Debug or Release, not \"{word}\"");
    }

    [Fact]
    public void ABuildBesideALauncherThatIsNamed_IsRefused_WhereverItIsNamed()
    {
        string release = Built("Release");

        Action named = () => LauncherLocator.Find(release, _repository.Path, "release");
        named.Should().Throw<UsageException>().WithMessage("*--launcher*build*");

        Environment.SetEnvironmentVariable(LauncherLocator.Variable, release);
        Action variable = () => LauncherLocator.Find(null, _repository.Path, "debug");
        variable.Should().Throw<UsageException>().WithMessage($"*{LauncherLocator.Variable}*build*");
        LauncherLocator.Find(null, _repository.Path).Should().Be(release);
    }

    private string Built(string configuration)
    {
        string directory = _repository.File(
            Path.Combine("src", "DualFrontier.Launcher", "bin", configuration, "net10.0"));
        Directory.CreateDirectory(directory);
        string dll = Path.Combine(directory, LauncherLocator.LauncherDll);
        File.WriteAllText(dll, "");
        return dll;
    }
}
