namespace DualFrontier.DevBridge.Client.Engine;

/// <summary>Says what an exit code means to somebody who does not know signals.</summary>
public static class ExitWords
{
    public static string Explain(int? exitCode) => exitCode switch
    {
        null => "nobody saw how the process ended",
        0 => "it ended by itself with exit code 0",
        134 => "it aborted itself (exit code 134): an unhandled exception or a fail-fast",
        135 => "it crashed on a bad memory access (exit code 135, SIGBUS)",
        136 => "it crashed on an arithmetic fault (exit code 136, SIGFPE)",
        139 => "it crashed in native code (exit code 139, a segmentation fault)",
        137 => "it was killed from outside (exit code 137, SIGKILL), for one the system running out of memory",
        143 => "it was asked to end by a signal (exit code 143, SIGTERM)",
        > 128 => $"a signal ended it (exit code {exitCode}, signal {exitCode - 128})",
        _ => $"it ended with exit code {exitCode}",
    };
}
