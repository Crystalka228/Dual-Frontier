using System;
using System.IO;
using DualFrontier.DevBridge.Client.Engine;

namespace DualFrontier.DevBridge.Cli;

/// <summary>What the command line takes from its surroundings; a test gives its own.</summary>
internal sealed record CliContext
{
    /// <summary>The environment variable that names the state directory.</summary>
    public const string StateVariable = "DF_DEVBRIDGE_STATE";

    public required TextWriter Output { get; init; }

    public required string CurrentDirectory { get; init; }

    public required string StateDirectory { get; init; }

    /// <summary>The last word on how an engine is started.</summary>
    public Func<EngineProcessOptions, EngineProcessOptions> Prepare { get; init; } = options => options;

    public static CliContext FromEnvironment()
    {
        string? state = Environment.GetEnvironmentVariable(StateVariable);
        if (string.IsNullOrEmpty(state))
        {
            string? runtime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
            state = !string.IsNullOrEmpty(runtime)
                ? Path.Combine(runtime, "df-devbridge")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "df-devbridge");
        }

        return new CliContext
        {
            Output = Console.Out,
            CurrentDirectory = Environment.CurrentDirectory,
            StateDirectory = state,
        };
    }
}
