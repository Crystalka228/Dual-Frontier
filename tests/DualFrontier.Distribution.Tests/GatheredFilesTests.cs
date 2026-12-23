using System;
using System.Threading.Tasks;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Distribution.Tests;

/// <summary>
/// What a publish refuses to assemble. Projects that only report files stand in for the Launcher and the mods, so
/// that nothing is built; which files the real ones report is seen in the published folder.
/// </summary>
public sealed class GatheredFilesTests : IDisposable
{
    private const string Gather = "GatherDistribution";

    private readonly ProjectCopy _project = new();

    [Fact]
    public async Task WithoutTheNativeLibrary_TheErrorNamesTheCommandsThatBuildIt()
    {
        _project.StandInForTheGame(nativeLibrary: false, builtForTheBridge: false, restoredForTheBridge: false);

        (int exitCode, string output) = await _project.RunAsync(Gather);

        exitCode.Should().NotBe(0);
        output.Should().Contain("The native library is not built")
            .And.Contain("cmake -S native/DualFrontier.Core.Native -B native/DualFrontier.Core.Native/build ")
            .And.Contain("cmake --build native/DualFrontier.Core.Native/build");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALauncherOfTheSameKindOfBuild_IsTaken(bool bridge)
    {
        _project.StandInForTheGame(nativeLibrary: true, builtForTheBridge: bridge, restoredForTheBridge: bridge);

        (int exitCode, string output) = await _project.RunAsync(Gather, $"DevBridge={bridge}");

        exitCode.Should().Be(0, output);
    }

    // The assembly and the dependency file each on its own: a restore changes only the one, a build beside this one
    // only the other.
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public async Task ALauncherOfTheOtherKindOfBuild_IsRefused(bool bridge, bool built, bool restored)
    {
        _project.StandInForTheGame(nativeLibrary: true, builtForTheBridge: built, restoredForTheBridge: restored);

        (int exitCode, string output) = await _project.RunAsync(Gather, $"DevBridge={bridge}");

        exitCode.Should().NotBe(0);
        output.Should().Contain("is of the other kind of build");
    }

    public void Dispose() => _project.Dispose();
}
