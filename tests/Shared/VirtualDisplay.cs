using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace DualFrontier.Tests.Shared;

/// <summary>
/// An X server without a screen, for a test that must not open a window on the desktop of whoever runs it, or
/// that sends keys which would go to the programs there. No window manager runs on it.
/// </summary>
internal sealed class VirtualDisplay : IDisposable
{
    private readonly Process _server;

    public VirtualDisplay()
    {
        // Without -noreset the server starts over when its last client leaves, and refuses one that comes then.
        var info = new ProcessStartInfo("Xvfb", "-displayfd 1 -screen 0 1280x720x24 -nolisten tcp -noreset")
        {
            RedirectStandardOutput = true,
        };
        _server = Process.Start(info)!;
        string? number = _server.StandardOutput.ReadLine();
        if (number is null)
        {
            _server.Dispose();
            throw new InvalidOperationException("Xvfb ended before it had a display");
        }
        Name = ":" + number;
    }

    /// <summary>Whether this computer has the program for it.</summary>
    public static bool IsInstalled => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':')
        .Any(directory => File.Exists(Path.Combine(directory, "Xvfb")));

    /// <summary>What DISPLAY has to say to reach it.</summary>
    public string Name { get; }

    public void Dispose()
    {
        _server.Kill();
        _server.WaitForExit();
        _server.Dispose();
    }
}
