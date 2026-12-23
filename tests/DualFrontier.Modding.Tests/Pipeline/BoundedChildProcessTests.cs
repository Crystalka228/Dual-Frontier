using System;
using System.Diagnostics;
using System.Threading.Tasks;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

public sealed class BoundedChildProcessTests
{
    [UnixFact]
    public async Task AChildThatLeavesItsOutputPipeHeldIsReportedNotAwaited()
    {
        // The shell exits at once; the process it leaves behind keeps both pipes open,
        // so the output never ends while that process lives.
        ProcessStartInfo info = new() { FileName = "/bin/sh" };
        info.ArgumentList.Add("-c");
        info.ArgumentList.Add("sleep 15 & exit 0");

        Func<Task> run = () => BoundedChildProcess.RunAsync(
            info, exitLimit: TimeSpan.FromSeconds(30), flushLimit: TimeSpan.FromSeconds(1));

        await run.Should().ThrowAsync<TimeoutException>();
    }

    [UnixFact]
    public async Task AChildThatOutlivesTheExitLimitIsReportedNotAwaited()
    {
        ProcessStartInfo info = new() { FileName = "/bin/sleep" };
        info.ArgumentList.Add("15");

        Func<Task> run = () => BoundedChildProcess.RunAsync(
            info, exitLimit: TimeSpan.FromSeconds(1), flushLimit: TimeSpan.FromSeconds(1));

        await run.Should().ThrowAsync<TimeoutException>().WithMessage("*did not exit*");
    }

    [UnixFact]
    public async Task AChildsExitCodeAndBothStreamsAreReturned()
    {
        ProcessStartInfo info = new() { FileName = "/bin/sh" };
        info.ArgumentList.Add("-c");
        info.ArgumentList.Add("echo out; echo err >&2; exit 3");

        BoundedChildProcess.Result result = await BoundedChildProcess.RunAsync(
            info, exitLimit: TimeSpan.FromSeconds(30), flushLimit: TimeSpan.FromSeconds(10));

        result.ExitCode.Should().Be(3);
        result.Stdout.Should().Contain("out");
        result.Stderr.Should().Contain("err");
    }
}

/// <summary>A test that runs Unix programs from <c>/bin</c>; skipped on Windows.</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class UnixFactAttribute : FactAttribute
{
    public UnixFactAttribute()
    {
        if (OperatingSystem.IsWindows()) Skip = "needs the Unix programs in /bin";
    }
}
