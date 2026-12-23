using System;
using Xunit;

namespace DualFrontier.Tests.Shared;

/// <summary>A test that starts Unix programs or reads <c>/proc</c>; skipped on Windows.</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class UnixFactAttribute : FactAttribute
{
    public UnixFactAttribute()
    {
        if (OperatingSystem.IsWindows())
        {
            Skip = "needs the programs and the /proc of a Unix system";
        }
    }
}
