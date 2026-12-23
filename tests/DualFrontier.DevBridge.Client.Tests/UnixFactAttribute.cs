using System;
using Xunit;

namespace DualFrontier.DevBridge.Client.Tests;

/// <summary>A test that runs bash, setsid and /proc; skipped on Windows.</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class UnixFactAttribute : FactAttribute
{
    public UnixFactAttribute()
    {
        if (OperatingSystem.IsWindows())
        {
            Skip = "needs bash, setsid and /proc";
        }
    }
}
