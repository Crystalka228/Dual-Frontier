using DualFrontier.Core.Interop.DevBridge;

namespace DualFrontier.DevBridge;

/// <summary>What a refused request says to a person. A tool goes by the status.</summary>
internal static class BridgeText
{
    public const string EngineHoldsThePause = "The engine holds the pause to edit mods. Ask again later.";

    /// <summary>The sentence for a status when nobody has a better one.</summary>
    public static string For(DevBridgeStatus status) => status switch
    {
        DevBridgeStatus.ErrSizeMismatch => "The request is not as long as the operation says.",
        DevBridgeStatus.ErrUnsupported => "This engine does not have the operation.",
        DevBridgeStatus.ErrInvalidArgument => "A value of the request is outside its range.",
        DevBridgeStatus.CondNotFound => "There is no such entity or component.",
        DevBridgeStatus.CondBufferTooSmall =>
            $"The reply would be longer than the {DevBridgeContract.MaxPayloadBytes} bytes of a message. Ask for less.",
        DevBridgeStatus.CondBusy => EngineHoldsThePause,
        DevBridgeStatus.CondPending => "The engine did not take the request in time. It was dropped and did nothing.",
        _ => string.Empty,
    };
}
