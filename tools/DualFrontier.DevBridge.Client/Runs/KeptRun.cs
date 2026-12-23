using System.Collections.Generic;
using DualFrontier.DevBridge.Client.Verdicts;

namespace DualFrontier.DevBridge.Client.Runs;

/// <summary>The run that is kept between calls.</summary>
public sealed record KeptRun
{
    public required string RunDirectory { get; init; }

    public required int KeeperPid { get; init; }

    public required ulong KeeperStart { get; init; }

    /// <summary>The failure announced at the start, as written.</summary>
    public string? Expect { get; init; }

    public string? LastFrame { get; set; }

    public long? Tick { get; set; }

    /// <summary>What went wrong in earlier calls; the verdict of the stop judges it with the rest.</summary>
    public List<RunFailure> Failures { get; init; } = new();

    public void Add(RunFailure failure)
    {
        if (!Failures.Exists(f => f.Code == failure.Code && f.What == failure.What))
        {
            Failures.Add(failure);
        }
    }
}
