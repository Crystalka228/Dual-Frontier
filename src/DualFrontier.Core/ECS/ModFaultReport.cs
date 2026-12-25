using System;
using DualFrontier.Core.Modding;

namespace DualFrontier.Core.ECS;

/// <summary>What the code of a mod was doing when it threw.</summary>
public enum ModActivity
{
    /// <summary>The tick of a system.</summary>
    Update,

    /// <summary>The handler of an event; the report names the event.</summary>
    EventHandler,

    /// <summary>Something else, which a host has reported.</summary>
    Other,
}

/// <summary>
/// The fault of a mod as text and numbers. It holds no exception and no type: either would keep the load
/// context of the mod alive (MOD_OS_ARCHITECTURE section 9.4, the unload chain).
/// </summary>
/// <param name="ModId">The mod at fault.</param>
/// <param name="System">
/// The full name of the system, or a name for the stage when no system ran; null when the host did not say.
/// </param>
/// <param name="Activity">What it was doing.</param>
/// <param name="EventType">The full name of the event a handler got; null otherwise.</param>
/// <param name="ExceptionKind">The full name of the type of the exception.</param>
/// <param name="Text">The text of the exception and its causes, on one line.</param>
public sealed record ModFaultReport(
    string ModId,
    string? System,
    ModActivity Activity,
    string? EventType,
    string ExceptionKind,
    string Text)
{
    /// <summary>
    /// Which load of the mod is at fault. While a mod is exchanged two loads of it share the id. 0 when the host
    /// did not say.
    /// </summary>
    public int ModLoad { get; init; }

    /// <summary>Makes the report of an exception.</summary>
    internal static ModFaultReport Of(
        string modId, string? system, ModActivity activity, string? eventType, Exception exception,
        int modLoad = 0)
    {
        (string kind, string text) = ExceptionText.Split(exception);
        return new ModFaultReport(modId, system, activity, eventType, kind, text) { ModLoad = modLoad };
    }

    /// <summary>The report in one sentence, for the log and for a tool.</summary>
    public string Describe()
    {
        string thrown = $"{ExceptionKind}: {Text}";
        return System is null ? thrown : $"system '{System}' in {During(Activity, EventType)}: {thrown}";
    }

    /// <summary>What a system was doing, in the words of the log.</summary>
    internal static string During(ModActivity activity, string? eventType) => activity switch
    {
        ModActivity.Update => "Update",
        ModActivity.EventHandler when eventType is not null => $"its handler of {eventType}",
        ModActivity.EventHandler => "an event handler",
        _ => "other code",
    };
}
