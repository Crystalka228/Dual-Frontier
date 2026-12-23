using System;
using Xunit;

namespace DualFrontier.Core.Tests.Scheduling;

/// <summary>
/// A load probe that runs only when <c>DF_EXTREME_LOAD=1</c>: its run time or load
/// does not belong in a default run. Opt in with a filter on its class alone, so the
/// probe shares the testhost with no other heavy class.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class ExtremeLoadFactAttribute : FactAttribute
{
    public ExtremeLoadFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("DF_EXTREME_LOAD") != "1")
        {
            Skip = "opt-in load probe: set DF_EXTREME_LOAD=1 and filter on this class alone";
        }
    }
}
