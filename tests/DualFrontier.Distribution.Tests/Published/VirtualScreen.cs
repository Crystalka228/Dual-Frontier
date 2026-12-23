using System;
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

    private readonly Lazy<VirtualDisplay> _display = new(() => new VirtualDisplay());

    /// <summary>What this computer lacks to start the game without a desktop; null when nothing.</summary>
    public static string? Missing
    {
        get
        {
            string? named = Environment.GetEnvironmentVariable("VK_DRIVER_FILES");
            bool driver = named?.Contains("lvp", StringComparison.Ordinal)
                ?? (Directory.Exists(Drivers) && Directory.EnumerateFiles(Drivers, "*lvp*").Any());
            return VirtualDisplay.IsInstalled && driver
                ? null
                : "needs Xvfb and the software Vulkan driver, the packages xvfb and mesa-vulkan-drivers";
        }
    }

    /// <summary>What DISPLAY has to say to reach it.</summary>
    public string Name => _display.Value.Name;

    public void Dispose()
    {
        if (_display.IsValueCreated)
            _display.Value.Dispose();
    }
}
