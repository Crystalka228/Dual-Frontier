using System;
using System.IO;

namespace DualFrontier.Application.Settings;

/// <summary>
/// Where the settings of the player are kept. This is the one place in <c>src</c> that names the folders of a user:
/// everything else gets the folder handed in, so that no test can reach the home of the person at the machine. The
/// variables are read through the function of the caller and not through the runtime's list of special folders, so
/// that what is tested is what runs.
/// </summary>
internal static class SettingsPlace
{
    /// <summary>
    /// The folder of the game named <paramref name="saveNamespace"/>: under <c>XDG_CONFIG_HOME</c>, or without an
    /// absolute one under <c>$HOME/.config</c>, and under <c>%APPDATA%</c> on Windows. A relative path is no place,
    /// because it would depend on where the program was started.
    /// </summary>
    /// <returns>
    /// Null when no variable names a place, and when the namespace is not the name of one folder, which would put
    /// the file somewhere else.
    /// </returns>
    public static string? DirectoryFor(string saveNamespace, Func<string, string?> environment, bool isWindows)
    {
        ArgumentNullException.ThrowIfNull(saveNamespace);
        ArgumentNullException.ThrowIfNull(environment);
        if (!IsOneFolderName(saveNamespace))
            return null;

        if (isWindows)
        {
            string? appData = environment("APPDATA");
            return IsAbsolute(appData, isWindows) ? Path.Combine(appData!, saveNamespace) : null;
        }

        string? configHome = environment("XDG_CONFIG_HOME");
        if (IsAbsolute(configHome, isWindows))
            return Path.Combine(configHome!, saveNamespace);

        string? home = environment("HOME");
        return IsAbsolute(home, isWindows) ? Path.Combine(home!, ".config", saveNamespace) : null;
    }

    private static bool IsOneFolderName(string name)
        => name.Length > 0 && name != "." && name != ".."
            && name.IndexOf('/') < 0 && name.IndexOf('\\') < 0 && name.IndexOf('\0') < 0;

    // By the rules of the system that is asked about, not of the one that runs.
    private static bool IsAbsolute(string? path, bool isWindows)
    {
        if (string.IsNullOrEmpty(path))
            return false;
        if (!isWindows)
            return path[0] == '/';
        if (path.StartsWith(@"\\", StringComparison.Ordinal))
            return true;
        return path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/';
    }
}
