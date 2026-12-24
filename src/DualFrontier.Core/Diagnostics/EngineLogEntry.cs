using System;

namespace DualFrontier.Core.Diagnostics;

/// <summary>How much an entry of the log matters.</summary>
public enum EngineLogLevel
{
    Debug,
    Info,
    Warning,
    Error,
}

/// <summary>The stream of the process that an entry goes to.</summary>
public enum EngineLogStream
{
    /// <summary>Standard error: what the engine says.</summary>
    Error,

    /// <summary>Standard output: what a mod says.</summary>
    Output,
}

/// <summary>One line of the log, as text only: an object of a mod in it would keep the mod loaded.</summary>
/// <param name="Time">When it was written, in UTC, by the clock of the computer.</param>
/// <param name="Level">How much it matters.</param>
/// <param name="Source">Who says it: the id of a mod, or a part of the engine.</param>
/// <param name="Text">What it says, on one line of bounded length.</param>
/// <param name="Mark">What the line begins with. The tools that read the log look for it.</param>
/// <param name="Stream">Where the line goes.</param>
public sealed record EngineLogEntry(
    DateTimeOffset Time,
    EngineLogLevel Level,
    string Source,
    string Text,
    string Mark,
    EngineLogStream Stream)
{
    /// <summary>The line as it is put out.</summary>
    public string Line => $"{Mark} {Text}";
}
