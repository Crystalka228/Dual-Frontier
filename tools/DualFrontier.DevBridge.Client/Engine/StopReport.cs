using System.Collections.Generic;
using DualFrontier.DevBridge.Client.Imaging;
using DualFrontier.DevBridge.Client.Replies;
using DualFrontier.DevBridge.Client.Verdicts;
namespace DualFrontier.DevBridge.Client.Engine;

/// <summary>What a stop saw.</summary>
public sealed record StopReport(
    IReadOnlyList<RunFailure> Failures, FrameImage? LastFrame, EngineStatus? Status, int? ExitCode);
