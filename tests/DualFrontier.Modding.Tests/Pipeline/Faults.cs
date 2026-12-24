using DualFrontier.Core.ECS;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>Reports of faults that no code has caused.</summary>
internal static class Faults
{
    internal const string Kind = "Tests.DeliberateException";

    internal static ModFaultReport Report(string modId, string text, string? system = null)
        => new(modId, system, ModActivity.Update, EventType: null, Kind, text);
}
