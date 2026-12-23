using System.Collections.Generic;
namespace DualFrontier.DevBridge.Client;

/// <summary>What is known about an engine whose connection ended.</summary>
/// <param name="EngineAlive">The process still runs: the connection is gone, not the engine.</param>
/// <param name="ExitCode">How the process ended, when somebody could see it.</param>
/// <param name="LogTail">The last lines the process wrote.</param>
/// <param name="Detail">What happened on the connection.</param>
public sealed record EngineLoss(bool EngineAlive, int? ExitCode, IReadOnlyList<string> LogTail, string Detail);
