namespace DualFrontier.DevBridge.Client.Verdicts;

/// <summary>One thing that went wrong, said so that a person who did not write the engine understands.</summary>
/// <param name="Code">One of <see cref="FailureCodes"/>.</param>
/// <param name="What">What happened.</param>
/// <param name="Where">What the run was doing then.</param>
/// <param name="Why">The cause as far as the tool can see it.</param>
public sealed record RunFailure(string Code, string What, string Where, string Why)
{
    /// <summary>
    /// What was seen of this failure and of nothing else, which an announced text is looked for in. Null
    /// when <see cref="What"/> and <see cref="Why"/> hold no guess of the tool.
    /// </summary>
    public string? Evidence { get; init; }

    /// <summary>For a hang, the thread that did not answer.</summary>
    public EngineThread? Thread { get; init; }

    /// <summary>A hang or a lost connection that has ended: the engine answered again.</summary>
    public bool Over { get; init; }

    /// <summary>For a hang that goes on: the bridge has answered something since, so not the whole engine hangs.</summary>
    public bool BridgeAnswered { get; init; }

    /// <summary>All of it on one line.</summary>
    public string Sentence => $"{Code}: {What} ({Where}): {Why}";

    private bool IsDeath => Code is FailureCodes.EngineCrashed or FailureCodes.EngineExited
        or FailureCodes.KilledFromOutside or FailureCodes.ExitUnseen;

    /// <summary>
    /// Whether <paramref name="later"/> is this failure seen again. A process dies once. A hang and a lost
    /// connection last until the engine answers, whatever each call says of them; a bridge that does not
    /// answer at all covers a hang of any thread, and as long as nothing has answered since this hang, a second
    /// thread shows no more than that. Everything else must be the same in kind and evidence; where a
    /// difference was drawn is no evidence.
    /// </summary>
    public bool IsSeenAgainIn(RunFailure later)
    {
        if (IsDeath && later.IsDeath)
        {
            return true;
        }

        if (Code != later.Code)
        {
            return false;
        }

        return Code switch
        {
            FailureCodes.EngineHung => !Over
                && (!BridgeAnswered || Thread == later.Thread
                    || Thread is EngineThread.Any || later.Thread is EngineThread.Any),
            FailureCodes.ConnectionLost => !Over,
            _ => What == later.What && (Evidence ?? Why) == (later.Evidence ?? later.Why),
        };
    }

    /// <summary>Equal in all but what became of it later.</summary>
    public bool IsEqualButForItsCourse(RunFailure other)
        => this with { Over = other.Over, BridgeAnswered = other.BridgeAnswered } == other;

    /// <summary>Whether an answer from <paramref name="thread"/> shows that this failure has ended.</summary>
    public bool IsEndedByAnswerOf(EngineThread thread) => !Over && Code switch
    {
        FailureCodes.EngineHung => Thread == thread || Thread is EngineThread.Any,
        FailureCodes.ConnectionLost => true,
        _ => false,
    };
}
