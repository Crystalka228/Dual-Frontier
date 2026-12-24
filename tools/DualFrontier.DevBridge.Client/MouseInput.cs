using DualFrontier.Core.Interop.DevBridge;

namespace DualFrontier.DevBridge.Client;

/// <summary>Something the mouse does, in the numbers of the contract.</summary>
/// <param name="X">Pixels from the left edge of the window.</param>
/// <param name="Y">Pixels from its upper edge.</param>
/// <param name="Action">One of <c>DevBridgeContract.Mouse*</c>.</param>
/// <param name="Button">One of <c>DevBridgeContract.Button*</c> for a click, else 0.</param>
/// <param name="Count">Clicks, or notches of the wheel, positive for up; 0 for a move.</param>
public sealed record MouseInput(int X, int Y, uint Action, uint Button, int Count)
{
    public static MouseInput Move(int x, int y) => new(x, y, DevBridgeContract.MouseMove, 0, 0);

    /// <param name="x">Pixels from the left edge of the window.</param>
    /// <param name="y">Pixels from its upper edge.</param>
    /// <param name="button">left, right or middle; left when it is null.</param>
    /// <param name="count">How often; once when it is null.</param>
    /// <exception cref="UsageException">There is no such button.</exception>
    public static MouseInput Click(int x, int y, string? button, int? count)
        => new(x, y, DevBridgeContract.MouseClick, ButtonOf(button), count ?? 1);

    /// <exception cref="UsageException">The wheel would not turn.</exception>
    public static MouseInput Wheel(int x, int y, int notches)
        => notches == 0
            ? throw new UsageException("the wheel turns by at least one notch, up or down, not by 0")
            : new(x, y, DevBridgeContract.MouseWheel, 0, notches);

    private static uint ButtonOf(string? word) => word switch
    {
        null or "left" => DevBridgeContract.ButtonLeft,
        "right" => DevBridgeContract.ButtonRight,
        "middle" => DevBridgeContract.ButtonMiddle,
        _ => throw new UsageException($"a button is left, right or middle, not \"{word}\""),
    };
}
