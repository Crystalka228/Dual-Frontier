using System.Collections.Generic;
using DualFrontier.DevBridge.Client.Verdicts;

namespace DualFrontier.DevBridge.Client.Runs;

/// <summary>The last lines of the log, from the engine or from its file, with what the reading showed.</summary>
public sealed record LogReading(RunVerdict Verdict, IReadOnlyList<string> Lines, bool FromEngine);
