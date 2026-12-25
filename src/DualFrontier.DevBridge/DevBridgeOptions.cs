using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace DualFrontier.DevBridge;

/// <summary>What the command line of the engine asks of the bridge.</summary>
/// <param name="SocketPath">Where the socket is made.</param>
/// <param name="StartPaused">Whether the bridge takes the pause before the first tick of the first scene.</param>
/// <param name="StartInMenu">Whether the engine starts in its main menu, where no scene runs.</param>
internal sealed record DevBridgeOptions(string SocketPath, bool StartPaused, bool StartInMenu)
{
    internal const string PathFlag = "--dev-bridge";
    internal const string PausedFlag = "--dev-bridge-paused";
    internal const string MenuFlag = "--dev-bridge-menu";

    /// <summary>
    /// How long a request waits for its thread. Longer than any gap between two ticks or frames, so
    /// only a long step or an engine that hangs reaches it.
    /// </summary>
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Reads the arguments. False means that they are refused, and <paramref name="refusal"/> says why
    /// in one sentence. No argument is no refusal: the options are null then and the engine runs
    /// without the bridge.
    /// </summary>
    public static bool TryParse(
        IReadOnlyList<string> args, out DevBridgeOptions? options, [NotNullWhen(false)] out string? refusal)
    {
        options = null;
        refusal = null;
        string? path = null;
        bool paused = false;
        bool inMenu = false;

        foreach (string arg in args)
        {
            if (arg.StartsWith(PathFlag + "=", StringComparison.Ordinal) && path is null)
                path = arg[(PathFlag.Length + 1)..];
            else if (arg == PausedFlag && !paused)
                paused = true;
            else if (arg == MenuFlag && !inMenu)
                inMenu = true;
            else if (arg == PathFlag)
                refusal = $"'{PathFlag}' needs the path of the socket: {PathFlag}=<path>.";
            else if (arg is PausedFlag or MenuFlag || arg.StartsWith(PathFlag + "=", StringComparison.Ordinal))
                refusal = $"'{arg}' is given twice.";
            else
                refusal = $"'{arg}' is not known. This build takes {PathFlag}=<path>, {PausedFlag} and {MenuFlag}.";

            if (refusal is not null)
                return false;
        }

        if (path is not null && string.IsNullOrWhiteSpace(path))
            refusal = $"'{PathFlag}=' has no path behind it.";
        else if (path is null && (paused || inMenu))
            refusal = $"'{(paused ? PausedFlag : MenuFlag)}' does nothing without {PathFlag}=<path>.";
        if (refusal is not null)
            return false;

        if (path is not null)
            options = new DevBridgeOptions(path, paused, inMenu);
        return true;
    }
}
