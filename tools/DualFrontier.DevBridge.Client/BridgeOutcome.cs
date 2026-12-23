namespace DualFrontier.DevBridge.Client;

/// <summary>How one call over the bridge ended.</summary>
public enum BridgeOutcome
{
    /// <summary>The engine did it and the reply fits the contract.</summary>
    Ok,

    /// <summary>The engine answered with a status other than DF_OK; nothing changed.</summary>
    Refused,

    /// <summary>The engine kept answering DF_COND_PENDING until the deadline; nothing was done.</summary>
    NotTaken,

    /// <summary>The connection stands and no answer came in time.</summary>
    Unresponsive,

    /// <summary>The connection ended before the answer.</summary>
    Lost,

    /// <summary>The engine sent something that the contract does not allow.</summary>
    Broken,
}
