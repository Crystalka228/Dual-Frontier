using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace DualFrontier.DevBridge.Client.Tests.Fakes;

internal sealed class StubObserver : IEngineObserver
{
    public bool Alive { get; set; }

    public int? ExitCode { get; set; } = 134;

    public List<string> Log { get; } = new() { "[Mod:a] loaded", "[FATAL] the main loop failed: boom" };

    public Task<EngineLoss> DescribeLossAsync(string detail, TimeSpan settle, CancellationToken cancellation)
        => Task.FromResult(new EngineLoss(Alive, ExitCode, Log, detail));
}
