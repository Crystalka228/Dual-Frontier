using System.Collections.Generic;
namespace DualFrontier.DevBridge.Client.Verdicts;

/// <summary>The kinds of failure a run can end with, the words a caller announces them by.</summary>
public static class FailureCodes
{
    public const string StartFailed = "start-failed";
    public const string EngineCrashed = "engine-crashed";
    public const string EngineExited = "engine-exited";
    public const string EngineHung = "engine-hung";
    public const string EngineKilled = "engine-killed";
    public const string ConnectionLost = "connection-lost";
    public const string BridgeFailed = "bridge-failed";
    public const string Degraded = "degraded";
    public const string ImagesDiffer = "images-differ";
    public const string ImagesUnchanged = "images-unchanged";

    public static IReadOnlyList<string> All { get; } =
    [
        StartFailed, EngineCrashed, EngineExited, EngineHung, EngineKilled,
        ConnectionLost, BridgeFailed, Degraded, ImagesDiffer, ImagesUnchanged,
    ];
}
