using System;
using Xunit;

namespace DualFrontier.Modding.Tests;

/// <summary>Skipped where file permissions do not bind: on Windows, and for root.</summary>
public sealed class UnprivilegedUnixFactAttribute : FactAttribute
{
    public UnprivilegedUnixFactAttribute()
    {
        if (OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess)
            Skip = "Requires a Unix user whom file permissions bind.";
    }
}
