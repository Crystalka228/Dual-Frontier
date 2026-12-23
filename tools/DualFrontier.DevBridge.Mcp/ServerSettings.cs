using System;
using System.IO;
using DualFrontier.DevBridge.Client;

namespace DualFrontier.DevBridge.Mcp;

/// <summary>
/// The parameters of the server, given by whoever configures it; a tool call changes none of them, so an
/// agent cannot choose what is executed or where files are written.
/// </summary>
internal sealed record ServerSettings
{
    public const string Usage =
        "usage: DualFrontier.DevBridge.Mcp [--launcher PATH] [--state DIR] [--references DIR]\n" +
        "  [--start-timeout SECONDS] [--wait SECONDS] [--quit-timeout SECONDS]\n" +
        "  [--display-script FILE] [--engine-script FILE]";

    public required string CurrentDirectory { get; init; }

    public required string StateDirectory { get; init; }

    public required string ReferencesDirectory { get; init; }

    public string? Launcher { get; init; }

    /// <summary>A bash script run in place of Xvfb.</summary>
    public string? DisplayScript { get; init; }

    /// <summary>A bash script run in place of the Launcher; the bridge options are its arguments.</summary>
    public string? EngineScript { get; init; }

    public TimeSpan? StartTimeout { get; init; }

    public DevBridgeClientOptions Client { get; init; } = new();

    public TimeSpan QuitTimeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <exception cref="UsageException">A parameter the server does not have, or a bad value.</exception>
    public static ServerSettings Parse(string[] args, string currentDirectory, string stateDirectory)
    {
        string current = currentDirectory;
        ServerSettings settings = new()
        {
            CurrentDirectory = current,
            StateDirectory = stateDirectory,
            ReferencesDirectory = string.Empty,
        };
        string? references = null;
        for (int i = 0; i < args.Length; i += 2)
        {
            string name = args[i];
            if (i + 1 >= args.Length)
            {
                throw new UsageException($"{name} needs a value\n{Usage}");
            }

            string value = args[i + 1];
            switch (name)
            {
                case "--launcher":
                    settings = settings with { Launcher = value };
                    break;
                case "--state":
                    settings = settings with { StateDirectory = Path.GetFullPath(value, current) };
                    break;
                case "--references":
                    references = Path.GetFullPath(value, current);
                    break;
                case "--display-script":
                    settings = settings with { DisplayScript = Path.GetFullPath(value, current) };
                    break;
                case "--engine-script":
                    settings = settings with { EngineScript = Path.GetFullPath(value, current) };
                    break;
                case "--start-timeout":
                    settings = settings with { StartTimeout = Seconds(name, value) };
                    break;
                case "--quit-timeout":
                    settings = settings with { QuitTimeout = Seconds(name, value) };
                    break;
                case "--wait":
                    settings = settings with { Client = Waiting(Seconds(name, value)) };
                    break;
                default:
                    throw new UsageException($"there is no parameter {name}\n{Usage}");
            }
        }

        return settings with { ReferencesDirectory = references ?? Path.Combine(settings.StateDirectory, "references") };
    }

    private static TimeSpan Seconds(string name, string value)
        => int.TryParse(value, out int seconds) && seconds > 0
            ? TimeSpan.FromSeconds(seconds)
            : throw new UsageException($"{name} is a number of seconds above 0, not \"{value}\"");

    private static DevBridgeClientOptions Waiting(TimeSpan wait)
        => new() { PendingDeadline = wait, ReplyTimeout = wait, ConnectTimeout = wait, BusyDeadline = wait };
}
