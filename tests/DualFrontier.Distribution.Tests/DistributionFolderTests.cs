using System;
using System.IO;
using System.Threading.Tasks;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Distribution.Tests;

/// <summary>
/// Which folder a publish deletes and fills. A mistake here costs somebody files that are not of the game, or puts
/// the development bridge into the folder of a player.
/// </summary>
public sealed class DistributionFolderTests : IDisposable
{
    private const string Empty = "EmptyDistributionFolder";
    private const string Refuse = "RefuseWhatMakesNoDistribution";

    private readonly ProjectCopy _project = new();

    [Fact]
    public async Task AFormerDistribution_IsEmptied_AndCanBeEmptiedAgain()
    {
        string stranger = _project.FolderWithAStranger("dist", withManifest: true);

        (int exitCode, string output) = await _project.RunAsync(Empty);

        exitCode.Should().Be(0, output);
        File.Exists(stranger).Should().BeFalse();
        // What the next publish recognises it by, also when this one stops before its files are copied.
        Directory.GetFileSystemEntries(Path.Combine(_project.Root, "dist")).Should()
            .Equal(Path.Combine(_project.Root, "dist", "game.manifest.json"));
    }

    [Fact]
    public async Task AFolderThatIsNoDistribution_IsRefusedAndKept()
    {
        string stranger = _project.FolderWithAStranger("dist", withManifest: false);

        (int exitCode, string output) = await _project.RunAsync(Empty);

        exitCode.Should().NotBe(0);
        output.Should().Contain("is no former distribution");
        File.Exists(stranger).Should().BeTrue();
    }

    [Fact]
    public async Task AFolderThatHoldsOnlyFolders_IsRefusedAndKept()
    {
        string inner = Path.Combine(_project.Root, "dist", "inner");
        Directory.CreateDirectory(inner);

        (int exitCode, string output) = await _project.RunAsync(Empty);

        exitCode.Should().NotBe(0);
        output.Should().Contain("is no former distribution");
        Directory.Exists(inner).Should().BeTrue();
    }

    [Fact]
    public async Task AnEmptyFolder_IsTaken()
    {
        Directory.CreateDirectory(Path.Combine(_project.Root, "dist"));

        (int exitCode, string output) = await _project.RunAsync(Empty);

        exitCode.Should().Be(0, output);
    }

    [Fact]
    public async Task NoPropertyFromTheCommandLine_PointsTheDeletionElsewhere()
    {
        // The manifest is there, so only the fixed path protects this folder.
        string stranger = _project.FolderWithAStranger("elsewhere", withManifest: true);
        string elsewhere = Path.GetDirectoryName(stranger)!;

        (int exitCode, string output) = await _project.RunAsync(
            Empty, "_DistributionFolder=" + elsewhere, "PublishDir=" + elsewhere, "OutDir=" + elsewhere);

        exitCode.Should().Be(0, output);
        File.Exists(stranger).Should().BeTrue();
        Directory.Exists(Path.Combine(_project.Root, "dist")).Should().BeTrue();
    }

    [Theory]
    [InlineData("DevBridge=true", "dist-devbridge", "dist")]
    [InlineData("DevBridge=false", "dist", "dist-devbridge")]
    public async Task EachKind_EmptiesTheFolderOfItsOwn(string property, string emptied, string kept)
    {
        string strangerInOwn = _project.FolderWithAStranger(emptied, withManifest: true);
        string strangerInOther = _project.FolderWithAStranger(kept, withManifest: true);

        (int exitCode, string output) = await _project.RunAsync(Empty, property);

        exitCode.Should().Be(0, output);
        File.Exists(strangerInOwn).Should().BeFalse();
        File.Exists(strangerInOther).Should().BeTrue();
    }

    [Theory]
    [InlineData("DevBridge=false")]
    [InlineData("DevBridge=true")]
    public async Task APlainRelease_IsNotRefused(string property)
    {
        (int exitCode, string output) = await _project.RunAsync(Refuse, "Configuration=Release", property);

        exitCode.Should().Be(0, output);
    }

    [Theory]
    [InlineData("Configuration=Debug", "is a Release build")]
    [InlineData("NoBuild=true", "without --no-build")]
    [InlineData("RuntimeIdentifier=solaris-x64", "cannot be made here")]
    [InlineData("RuntimeIdentifier=linux-s390x", "cannot be made here")]
    [InlineData("OutDir=../elsewhere/", "OutDir is set")]
    [InlineData("UseAppHost=false", "no program to start")]
    [InlineData("PublishDir=../elsewhere/", "and nowhere else")]
    [InlineData("PublishDir=../dist-devbridge/", "and nowhere else")]
    public async Task WhatMakesNoDistribution_IsRefusedWithTheReason(string property, string reason)
    {
        // Of two values for one property the last one counts.
        (int exitCode, string output) = await _project.RunAsync(Refuse, "Configuration=Release", property);

        exitCode.Should().NotBe(0);
        output.Should().Contain(reason);
    }

    [Fact]
    public async Task TheBridge_IsRefusedInTheFolderOfAPlayer()
    {
        (int exitCode, string output) = await _project.RunAsync(
            Refuse, "Configuration=Release", "DevBridge=true", "PublishDir=../dist/");

        exitCode.Should().NotBe(0);
        output.Should().Contain("and nowhere else");
    }

    public void Dispose() => _project.Dispose();
}
