using System;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DualFrontier.Tests.Shared;

/// <summary>Runs a process to its end, and never waits for it without a limit.</summary>
internal static class BoundedChildProcess
{
    /// <summary>The same as <see cref="RunAsync"/> for a caller that cannot await.</summary>
    internal static Result Run(ProcessStartInfo info, TimeSpan exitLimit, TimeSpan flushLimit)
        => RunAsync(info, exitLimit, flushLimit).GetAwaiter().GetResult();

    /// <summary>
    /// Runs <paramref name="info"/> with redirected output. A process left behind by the
    /// child can hold the pipes open, so the wait for the end of output is bounded too.
    /// Either limit ends in a <see cref="TimeoutException"/> with the output so far.
    /// </summary>
    internal static async Task<Result> RunAsync(ProcessStartInfo info, TimeSpan exitLimit, TimeSpan flushLimit)
    {
        info.UseShellExecute = false;
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;

        StringBuilder stdout = new();
        StringBuilder stderr = new();
        using Process process = new() { StartInfo = info };
        process.OutputDataReceived += (_, e) => Append(stdout, e.Data);
        process.ErrorDataReceived += (_, e) => Append(stderr, e.Data);

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        if (!process.WaitForExit(exitLimit))
        {
            try { process.Kill(entireProcessTree: true); } catch { /* best-effort */ }
            throw Failure($"did not exit within {exitLimit.TotalSeconds}s");
        }

        using CancellationTokenSource flush = new(flushLimit);
        try
        {
            // Unlike WaitForExit, this waits for the end of both streams and can be cancelled.
            await process.WaitForExitAsync(flush.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw Failure($"exited with code {process.ExitCode} but its output stayed open "
                + $"for {flushLimit.TotalSeconds}s: a process it started holds the pipes");
        }

        return new Result(process.ExitCode, Read(stdout), Read(stderr));

        TimeoutException Failure(string what) => new(
            $"`{info.FileName} {string.Join(' ', info.ArgumentList)}` {what}.\n"
            + $"stdout:\n{Read(stdout)}\nstderr:\n{Read(stderr)}");
    }

    private static void Append(StringBuilder to, string? line)
    {
        if (line is null) return;
        lock (to) to.AppendLine(line);
    }

    private static string Read(StringBuilder from)
    {
        lock (from) return from.ToString();
    }

    internal readonly record struct Result(int ExitCode, string Stdout, string Stderr);
}
