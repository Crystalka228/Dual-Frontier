using System;
using System.Diagnostics;

namespace DualFrontier.Tests.Shared;

/// <summary>Asks git about the repository.</summary>
internal static class Git
{
    // An answer takes a moment; the limits only stop a hang.
    private static readonly TimeSpan ExitLimit = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan FlushLimit = TimeSpan.FromSeconds(10);

    /// <summary>The lines git prints. A refusal of git is an <see cref="InvalidOperationException"/>.</summary>
    public static string[] Lines(params string[] arguments)
    {
        ProcessStartInfo info = new("git", arguments) { WorkingDirectory = Repository.Root };
        BoundedChildProcess.Result git = BoundedChildProcess.Run(info, ExitLimit, FlushLimit);
        return git.ExitCode == 0
            ? git.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : throw new InvalidOperationException(
                $"git {string.Join(' ', arguments)} ended with {git.ExitCode}: {git.Stderr}");
    }
}
