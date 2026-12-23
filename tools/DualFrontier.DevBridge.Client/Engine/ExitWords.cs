namespace DualFrontier.DevBridge.Client.Engine;

/// <summary>Who ended a process, as far as its exit code tells.</summary>
public enum ExitKind
{
    /// <summary>Nobody recorded the code.</summary>
    Unseen,

    /// <summary>Exit code 0.</summary>
    Clean,

    /// <summary>Another exit code of its own.</summary>
    Error,

    /// <summary>A signal that a process brings on itself.</summary>
    Crash,

    /// <summary>A signal that somebody else sends.</summary>
    FromOutside,
}

/// <summary>Says what an exit code means to somebody who does not know signals.</summary>
public static class ExitWords
{
    /// <summary>The code of a process ended by SIGKILL.</summary>
    public const int Killed = 137;

    // A shell gives 128 and the number of the signal, and the highest signal is 64.
    private const int HighestSignal = 128 + 64;

    public static ExitKind KindOf(int? exitCode) => exitCode switch
    {
        null => ExitKind.Unseen,
        0 => ExitKind.Clean,

        // ILL, TRAP, ABRT, BUS, FPE, SEGV, SYS.
        132 or 133 or 134 or 135 or 136 or 139 or 159 => ExitKind.Crash,
        > 128 and <= HighestSignal => ExitKind.FromOutside,
        _ => ExitKind.Error,
    };

    /// <summary>The code and the signal alone, without a word on what may have caused them.</summary>
    public static string Fact(int? exitCode) => exitCode switch
    {
        null => "no exit code was seen",
        134 => "exit code 134, SIGABRT",
        135 => "exit code 135, SIGBUS",
        136 => "exit code 136, SIGFPE",
        137 => "exit code 137, SIGKILL",
        139 => "exit code 139, SIGSEGV, a segmentation fault",
        143 => "exit code 143, SIGTERM",
        > 128 and <= HighestSignal => $"exit code {exitCode}, signal {exitCode - 128}",
        _ => $"exit code {exitCode}",
    };

    public static string Explain(int? exitCode) => exitCode switch
    {
        null => "nobody saw how the process ended",
        0 => "it ended by itself with exit code 0",
        134 => $"it aborted ({Fact(exitCode)}), as a process does after an unhandled exception or a fail-fast",
        135 => $"it crashed on a bad memory access ({Fact(exitCode)})",
        136 => $"it crashed on an arithmetic fault ({Fact(exitCode)})",
        139 => $"it crashed in native code ({Fact(exitCode)})",
        137 => $"it was killed from outside ({Fact(exitCode)}), as the system does when memory runs out",
        143 => $"it was asked to end by a signal from outside ({Fact(exitCode)})",
        _ => KindOf(exitCode) switch
        {
            ExitKind.Crash => $"it crashed ({Fact(exitCode)})",
            ExitKind.FromOutside => $"a signal from outside ended it ({Fact(exitCode)})",
            _ => $"it ended with exit code {exitCode}",
        },
    };
}
