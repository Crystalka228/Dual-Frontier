using System;
using System.IO;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Runs;

namespace DualFrontier.DevBridge.Cli;

/// <summary>What the command line takes from its surroundings; a test gives its own.</summary>
internal sealed record CliContext
{
    public required TextWriter Output { get; init; }

    public required string CurrentDirectory { get; init; }

    public required string StateDirectory { get; init; }

    /// <summary>The last word on how an engine is started.</summary>
    public Func<EngineProcessOptions, EngineProcessOptions> Prepare { get; init; } = options => options;

    public static CliContext FromEnvironment() => new()
    {
        Output = Console.Out,
        CurrentDirectory = Environment.CurrentDirectory,
        StateDirectory = RunStore.DefaultDirectory(),
    };
}
