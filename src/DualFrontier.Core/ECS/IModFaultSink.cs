namespace DualFrontier.Core.ECS;

/// <summary>
/// Hears that the code of a mod has thrown (CONCURRENCY_AND_MEMORY_MODEL section 7, fault policy). The
/// reporter goes on after the call, so the sink decides what becomes of the mod.
/// </summary>
internal interface IModFaultSink
{
    /// <summary>
    /// Takes a report. It is called on the thread of the fault, inside a phase or an event delivery, so it must
    /// be thread-safe and short, and it must not throw.
    /// </summary>
    /// <returns>
    /// Whether the mod is loaded, so that its systems have to stop. Code of a mod can still throw after its unload.
    /// </returns>
    bool ReportFault(ModFaultReport report);
}

/// <summary>Drops every report, for a host that runs no mods.</summary>
internal sealed class NullModFaultSink : IModFaultSink
{
    public bool ReportFault(ModFaultReport report) => true;
}
