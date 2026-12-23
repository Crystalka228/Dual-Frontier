using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace DualFrontier.Distribution.Tests.Published;

/// <summary>
/// A virtual display that the tests of one class share, so that no window opens on the desktop of whoever
/// runs them. It starts with the first use: a class whose tests are all skipped needs none.
/// </summary>
public sealed class VirtualScreen : IDisposable
{
    private const string Drivers = "/usr/share/vulkan/icd.d";

    private readonly Lazy<(Process Server, string Name)> _started = new(Start);

    /// <summary>What this computer lacks to start the game without a desktop; null when nothing.</summary>
    public static string? Missing
    {
        get
        {
            bool display = Environment.GetEnvironmentVariable("PATH")!.Split(':')
                .Any(directory => File.Exists(Path.Combine(directory, "Xvfb")));
            string? named = Environment.GetEnvironmentVariable("VK_DRIVER_FILES");
            bool driver = named?.Contains("lvp", StringComparison.Ordinal)
                ?? (Directory.Exists(Drivers) && Directory.EnumerateFiles(Drivers, "*lvp*").Any());
            return display && driver
                ? null
                : "needs Xvfb and the software Vulkan driver, the packages xvfb and mesa-vulkan-drivers";
        }
    }

    /// <summary>What DISPLAY has to say to reach it.</summary>
    public string Name => _started.Value.Name;

    public void Dispose()
    {
        if (!_started.IsValueCreated)
            return;
        using Process server = _started.Value.Server;
        server.Kill();
        server.WaitForExit();
    }

    private static (Process, string) Start()
    {
        // Without -noreset the server starts over when its last client leaves, and refuses one that comes then.
        var info = new ProcessStartInfo("Xvfb", "-displayfd 1 -screen 0 1280x720x24 -nolisten tcp -noreset")
        {
            RedirectStandardOutput = true,
        };
        Process server = Process.Start(info)!;
        string? number = server.StandardOutput.ReadLine();
        return number is not null
            ? (server, ":" + number)
            : throw new InvalidOperationException("Xvfb ended before it had a display");
    }
}
