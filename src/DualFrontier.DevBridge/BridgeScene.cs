using DualFrontier.Application.Loop;

namespace DualFrontier.DevBridge;

/// <summary>
/// What a call needs of the scene that runs. Whoever holds one holds the whole session, so nothing keeps it
/// beyond the call or the posted work it was taken for.
/// </summary>
internal sealed class BridgeScene
{
    private volatile bool _holdIsDue;

    /// <param name="loop">The loop of the session.</param>
    /// <param name="probe">The view of the session.</param>
    /// <param name="startsHeld">Whether the bridge takes the pause ahead of the first tick.</param>
    public BridgeScene(GameLoop loop, EngineProbe probe, bool startsHeld)
    {
        Loop = loop;
        Probe = probe;
        _holdIsDue = startsHeld;
    }

    public GameLoop Loop { get; }

    public EngineProbe Probe { get; }

    /// <summary>
    /// Whether anybody holds the pause. A hold that the first turn of the simulation thread will take counts
    /// already, because no tick runs before it. Any thread may read it.
    /// </summary>
    public bool IsPaused => _holdIsDue || Probe.PauseOwners != PauseOwners.None;

    /// <summary>Takes the hold that is due. For the simulation thread, before anything a tool has asked.</summary>
    public void TakeHold()
    {
        if (!_holdIsDue)
            return;
        Loop.PauseForBridge();
        _holdIsDue = false;
    }
}
