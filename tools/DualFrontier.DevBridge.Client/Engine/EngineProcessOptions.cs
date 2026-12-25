using System;
using System.Collections.Generic;
namespace DualFrontier.DevBridge.Client.Engine;

/// <summary>How to start one engine.</summary>
public sealed record EngineProcessOptions
{
    /// <summary>Holds the socket, the logs and the record of the run. Created private when missing.</summary>
    public required string RunDirectory { get; init; }

    /// <summary>The Launcher DLL; see <see cref="LauncherLocator"/>. Unused with <see cref="EngineCommand"/>.</summary>
    public string? Launcher { get; init; }

    /// <summary>A command to run in place of <c>dotnet &lt;Launcher&gt;</c>; the bridge options are appended.</summary>
    public IReadOnlyList<string>? EngineCommand { get; init; }

    /// <summary>The virtual display; <c>-displayfd 4</c> is appended and it writes its number there.</summary>
    public IReadOnlyList<string> DisplayCommand { get; init; } =
        ["Xvfb", "-screen", "0", "1280x720x24", "-nolisten", "tcp"];

    /// <summary>Start paused at tick 0. With <see cref="StartInMenu"/> that counts for the first scene.</summary>
    public bool Paused { get; init; }

    /// <summary>Start in the main menu, where no scene runs yet.</summary>
    public bool StartInMenu { get; init; }

    /// <summary>
    /// Where the engine keeps the files of a player, its settings among them. Default: <c>config</c> in the run
    /// directory, so that a run neither reads nor changes the settings of whoever sits at the computer.
    /// </summary>
    public string? ConfigHome { get; init; }

    /// <summary>Draw on the real card in place of the software driver.</summary>
    public bool UseGpu { get; init; }

    public TimeSpan StartTimeout { get; init; } = TimeSpan.FromMinutes(2);

    public DevBridgeClientOptions Client { get; init; } = new();

    /// <summary>What runs the keeper script; a test names a program that is not there.</summary>
    internal IReadOnlyList<string> KeeperCommand { get; init; } = ["setsid", "bash"];
}
