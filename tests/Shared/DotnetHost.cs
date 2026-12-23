using System;
using System.Collections;
using System.Diagnostics;
using System.IO;

namespace DualFrontier.Tests.Shared;

/// <summary>The dotnet program, for the processes a test starts.</summary>
internal static class DotnetHost
{
    /// <summary>
    /// The program that runs this test: it has the version the tests were built with, and it need not be on the
    /// PATH. Under another host the one DOTNET_ROOT names, and the PATH last.
    /// </summary>
    public static string Path { get; } = Find();

    /// <summary>
    /// A command of the SDK, free of the build around the test. <c>dotnet test</c> leaves settings of its own
    /// MSBuild behind, a DevBridge from the caller's environment would be read as the property, and a node that
    /// stays would hold the pipes open.
    /// </summary>
    public static ProcessStartInfo Command(params string[] arguments)
    {
        ProcessStartInfo info = new(Path, arguments) { CreateNoWindow = true };
        foreach (DictionaryEntry variable in Environment.GetEnvironmentVariables())
        {
            string name = (string)variable.Key;
            if (name.StartsWith("MSBUILD", StringComparison.OrdinalIgnoreCase)
                || name.Equals("DevBridge", StringComparison.OrdinalIgnoreCase))
            {
                info.Environment.Remove(name);
            }
        }

        info.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        return info;
    }

    /// <summary>
    /// A <see cref="Command"/> that compiles. The compiler server is off as well, because it outlives the build
    /// and would hold the pipes open like a node.
    /// </summary>
    public static ProcessStartInfo Build(params string[] arguments)
        => Command([.. arguments, "-p:UseSharedCompilation=false"]);

    private static string Find()
    {
        if (System.IO.Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet")
        {
            return Environment.ProcessPath!;
        }

        string named = System.IO.Path.Combine(
            Environment.GetEnvironmentVariable("DOTNET_ROOT") ?? "", OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
        return File.Exists(named) ? named : "dotnet";
    }
}
