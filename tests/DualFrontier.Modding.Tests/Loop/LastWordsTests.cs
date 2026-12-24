using System;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Loop;

/// <summary>
/// What the log still holds when the game ends itself or is about to. The process is a real one, because the thread
/// that puts lines out dies with it.
/// </summary>
public sealed class LastWordsTests
{
    [Theory]
    [InlineData(DyingGame.MissedFence, "EngineSession shutdown fence FAILED")]
    [InlineData(DyingGame.LostDevice, "DEVICE LOST")]
    public async Task AProcessThatIsEndedOnPurpose_LosesNoLine(string end, string saysAfterThem)
    {
        string[] lines = await StandardErrorOf(end);

        lines.Count(line => line.StartsWith("[ERROR][dying]", StringComparison.Ordinal)).Should().Be(DyingGame.Lines);
        string.Join('\n', lines.SkipWhile(line => line != $"[ERROR][dying] line {DyingGame.Lines}"))
            .Should().Contain(saysAfterThem);
    }

    [Fact]
    public async Task TheReasonOfAFailedLoop_IsOutBeforeTheReleaseThatCanEndTheProcess()
    {
        string[] lines = await StandardErrorOf(DyingGame.FailedLoop);

        lines.Should().HaveCount(2);
        lines[0].Should().StartWith("[FATAL] ").And.Contain("frame boom");
        lines[1].Should().StartWith("[STACK] ");
    }

    private static async Task<string[]> StandardErrorOf(string end)
    {
        BoundedChildProcess.Result process = await BoundedChildProcess.RunAsync(
            DotnetHost.Command("exec", typeof(DyingGame).Assembly.Location, end),
            exitLimit: TimeSpan.FromMinutes(2), flushLimit: TimeSpan.FromSeconds(10));
        process.ExitCode.Should().NotBe(0);
        return process.Stderr.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
    }
}
