using System;
using System.Collections.Generic;
using System.IO;
namespace DualFrontier.DevBridge.Client.Engine;

/// <summary>Finds the built Launcher and tells whether it was built with the development bridge.</summary>
public static class LauncherLocator
{
    public const string LauncherDll = "DualFrontier.Launcher.dll";

    /// <summary>The environment variable that names the Launcher: its directory or its DLL.</summary>
    public const string Variable = "DF_LAUNCHER";

    // In the order in which they are looked for when no build is named.
    private static readonly string[] Configurations = ["Release", "Debug"];

    /// <summary>What every front end says about the two builds.</summary>
    public const string RestartNote = "The mods of the scene can be restarted in a Debug build only.";

    /// <summary>The commands that build a Launcher with the bridge, from the root of the repository.</summary>
    public const string BuildCommands =
        "  cmake -S native/DualFrontier.Core.Native -B native/DualFrontier.Core.Native/build-devbridge -G Ninja -DCMAKE_BUILD_TYPE=Release -DDF_DEVBRIDGE=ON\n" +
        "  cmake --build native/DualFrontier.Core.Native/build-devbridge\n" +
        "  dotnet build DualFrontier.sln -c Release -p:DevBridge=true\n" +
        "  for a Debug build: the last command with -c Debug";

    /// <summary>
    /// The Launcher DLL at <paramref name="named"/> (a directory or the DLL); without it the one that
    /// <see cref="Variable"/> names, else the Release and then the Debug build of the repository that
    /// holds <paramref name="startDirectory"/>. With <paramref name="build"/> that build only. Null when
    /// there is none.
    /// </summary>
    /// <exception cref="UsageException">
    /// <paramref name="build"/> is no build, or stands beside a Launcher that is named.
    /// </exception>
    public static string? Find(string? named, string startDirectory, string? build = null)
    {
        string? wanted = Configuration(build);
        string source = string.IsNullOrEmpty(named) ? Variable : "--launcher";
        named ??= Environment.GetEnvironmentVariable(Variable);
        if (!string.IsNullOrEmpty(named))
        {
            if (wanted is not null)
            {
                throw new UsageException(
                    $"{source} names a Launcher and a build chooses one; give the build or {source}, not both");
            }

            string full = Path.GetFullPath(named, startDirectory);
            string dll = Directory.Exists(full) ? Path.Combine(full, LauncherDll) : full;
            return File.Exists(dll) ? dll : null;
        }

        foreach (string configuration in wanted is null ? Configurations : [wanted])
        {
            foreach (DirectoryInfo directory in Upwards(startDirectory))
            {
                string dll = Path.Combine(
                    directory.FullName, "src", "DualFrontier.Launcher", "bin", configuration, "net10.0", LauncherDll);
                if (File.Exists(dll))
                {
                    return dll;
                }
            }
        }

        return null;
    }

    /// <summary>The configuration a word names, in any case of letters; null for no word.</summary>
    /// <exception cref="UsageException">The word names no build.</exception>
    public static string? Configuration(string? build)
    {
        if (build is null)
        {
            return null;
        }

        foreach (string configuration in Configurations)
        {
            if (string.Equals(build, configuration, StringComparison.OrdinalIgnoreCase))
            {
                return configuration;
            }
        }

        throw new UsageException($"a build is Debug or Release, not \"{build}\"");
    }

    /// <summary>What to say when the repository holds no Launcher of the build that was asked for.</summary>
    public static string NotBuilt(string build)
        => $"there is no {Configuration(build)} build of the Launcher in this repository; build it:\n{BuildCommands}";

    /// <summary>What to say when nothing is at the place the caller named.</summary>
    public static string Missing(string named) => $"there is no Launcher at {named}; build it:\n{BuildCommands}";

    /// <summary>
    /// A build with the bridge lists the bridge assembly among the Launcher's dependencies. The list is
    /// written again by every build, while a DLL left from an earlier one stays in the directory.
    /// </summary>
    public static bool HasBridge(string launcherDll)
    {
        string dependencies = Path.ChangeExtension(launcherDll, ".deps.json");
        return File.Exists(dependencies)
            ? File.ReadAllText(dependencies).Contains("\"DualFrontier.DevBridge/", StringComparison.Ordinal)
            : File.Exists(Path.Combine(Path.GetDirectoryName(launcherDll)!, "DualFrontier.DevBridge.dll"));
    }

    private static IEnumerable<DirectoryInfo> Upwards(string start)
    {
        for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
        {
            yield return directory;
        }
    }
}
