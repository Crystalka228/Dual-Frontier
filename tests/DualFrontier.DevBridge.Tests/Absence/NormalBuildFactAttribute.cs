using System;
using Xunit;

namespace DualFrontier.DevBridge.Tests.Absence;

/// <summary>
/// A test of the output of a normal build. A bridge build writes to the same directories, so it is
/// skipped there.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class NormalBuildFactAttribute : FactAttribute
{
    public NormalBuildFactAttribute()
    {
#if DF_DEVBRIDGE
        Skip = "this is a build with the bridge";
#endif
    }
}
