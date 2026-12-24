using System;
using System.Threading.Tasks;
using AwesomeAssertions;
using DualFrontier.Modding.Tests.Loop;
using DualFrontier.Tests.Shared;
using Xunit;

namespace DualFrontier.Modding.Tests.Menu;

/// <summary>
/// The files of a mod may change at any time, and the version that lies there runs after the next switch or reload
/// (MOD_OS_ARCHITECTURE section 1.3, what the load context of a mod does).
/// </summary>
public sealed class ChangedModFilesTests
{
    [Theory]
    [InlineData(ChangedModFiles.WhileItRuns, ChangedModFiles.Overwritten)]
    [InlineData(ChangedModFiles.WhileItRuns, ChangedModFiles.Moved)]
    [InlineData(ChangedModFiles.AfterARefusedLoad, ChangedModFiles.Overwritten)]
    [InlineData(ChangedModFiles.AfterARefusedLoad, ChangedModFiles.Moved)]
    [InlineData(ChangedModFiles.BetweenOffAndOn, ChangedModFiles.Overwritten)]
    [InlineData(ChangedModFiles.BetweenOffAndOn, ChangedModFiles.Moved)]
    [InlineData(ChangedModFiles.OfASharedMod, ChangedModFiles.Overwritten)]
    [InlineData(ChangedModFiles.OfASharedMod, ChangedModFiles.Moved)]
    public Task AnAssemblyThatIsReplaced_IsTheOneThatRunsNext_AndTheGameLives(string when, string how) => Play(when, how);

    [Theory]
    [InlineData(ChangedModFiles.Overwritten)]
    [InlineData(ChangedModFiles.Moved)]
    public Task TenVersionsOneAfterAnother_LeaveNothingBehind(string how) => Play(ChangedModFiles.TenTimes, how);

    [Theory]
    [InlineData(ChangedModFiles.EndIsMissing)]
    [InlineData(ChangedModFiles.EndIsEmpty)]
    public Task AnAssemblyThatIsNotWholeYet_IsRefused_AndTheGameLives(string how) => Play(ChangedModFiles.CutOff, how);

    private static async Task Play(string when, string how)
    {
        BoundedChildProcess.Result process = await BoundedChildProcess.RunAsync(
            DotnetHost.Command("exec", typeof(DyingGame).Assembly.Location, ChangedModFiles.Command, when, how),
            exitLimit: TimeSpan.FromMinutes(2), flushLimit: TimeSpan.FromSeconds(10));

        process.Stdout.Should().Contain(ChangedModFiles.WentWell, process.Stderr);
        process.ExitCode.Should().Be(0, process.Stderr);
    }
}
