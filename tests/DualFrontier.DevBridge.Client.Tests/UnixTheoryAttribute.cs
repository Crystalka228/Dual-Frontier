using System;
using Xunit;

namespace DualFrontier.DevBridge.Client.Tests;

/// <summary>A test with cases that runs bash, setsid and /proc; skipped on Windows.</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class UnixTheoryAttribute : TheoryAttribute
{
    public UnixTheoryAttribute()
    {
        if (OperatingSystem.IsWindows())
        {
            Skip = "needs bash, setsid and /proc";
        }
    }
}
