using System.Collections.Generic;
namespace DualFrontier.DevBridge.Client.Verdicts;

/// <summary>The kinds of failure a run can end with, the words a caller announces them by.</summary>
public static class FailureCodes
{
    public const string StartFailed = "start-failed";

    /// <summary>The process ended itself by a signal: an unhandled exception, a fail-fast, a memory fault.</summary>
    public const string EngineCrashed = "engine-crashed";

    /// <summary>The process ended with an exit code of its own when nobody had asked, or with an error.</summary>
    public const string EngineExited = "engine-exited";

    /// <summary>Somebody else ended the process with a signal.</summary>
    public const string KilledFromOutside = "killed-from-outside";

    /// <summary>The process is gone and its exit code was not recorded.</summary>
    public const string ExitUnseen = "exit-unseen";

    public const string EngineHung = "engine-hung";

    /// <summary>The tool had to kill it, and no other failure of the run is the reason.</summary>
    public const string EngineKilled = "engine-killed";

    public const string ConnectionLost = "connection-lost";
    public const string BridgeFailed = "bridge-failed";
    public const string Degraded = "degraded";
    public const string StepShort = "step-short";
    public const string ImagesDiffer = "images-differ";
    public const string ImagesUnchanged = "images-unchanged";
    public const string ToolFailed = "tool-failed";

    public static IReadOnlyList<string> All { get; } =
    [
        StartFailed, EngineCrashed, EngineExited, KilledFromOutside, ExitUnseen, EngineHung, EngineKilled,
        ConnectionLost, BridgeFailed, Degraded, StepShort, ImagesDiffer, ImagesUnchanged, ToolFailed,
    ];
}
