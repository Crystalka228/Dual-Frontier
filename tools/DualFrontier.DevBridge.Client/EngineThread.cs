using DualFrontier.Core.Interop.DevBridge;

namespace DualFrontier.DevBridge.Client;

/// <summary>Which thread of the engine serves an operation, by the groups of the contract.</summary>
public enum EngineThread
{
    /// <summary>The bridge itself: an answer needs no other thread of the engine.</summary>
    Any,

    Simulation,

    /// <summary>Window, picture and quit.</summary>
    Main,
}

internal static class EngineThreads
{
    public static EngineThread Of(DevBridgeOp op) => DevBridgeContract.GroupOf(op) switch
    {
        DevBridgeContract.GroupMain => EngineThread.Main,
        DevBridgeContract.GroupSim or DevBridgeContract.GroupNativeSim => EngineThread.Simulation,
        _ => EngineThread.Any,
    };
}
