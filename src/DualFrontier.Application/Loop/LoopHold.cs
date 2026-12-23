using DualFrontier.Application.Modding;

namespace DualFrontier.Application.Loop;

/// <summary>
/// The hold of the engine on a <see cref="GameLoop"/>. The pause alone does not say when the tick in progress
/// has ended, so a piece of work is posted after it: the loop runs it between two ticks, and the next tick then
/// finds the pause.
/// </summary>
internal sealed class LoopHold : ISimulationHold
{
    private readonly GameLoop _loop;
    private SimulationWork<bool>? _turn;

    public LoopHold(GameLoop loop) => _loop = loop;

    /// <inheritdoc />
    public bool IsStill => _turn is null || _turn.Completion.IsCompletedSuccessfully;

    /// <inheritdoc />
    public void Take()
    {
        _loop.SetPaused(true);

        // A loop that has not started runs no tick and no work.
        _turn = _loop.HasStarted ? _loop.Post(static () => true) : null;
    }

    /// <inheritdoc />
    public void Release()
    {
        _turn?.TryWithdraw();
        _turn = null;
        _loop.SetPaused(false);
    }
}
