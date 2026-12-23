using DualFrontier.Core.Interop.DevBridge;

namespace DualFrontier.DevBridge.Client;

/// <summary>A key to send, in the numbers of the contract.</summary>
/// <param name="Key">The name of the key; the engine knows which there are.</param>
/// <param name="Action">One of <c>DevBridgeContract.Key*</c>.</param>
/// <param name="Modifiers">Bits of <c>DevBridgeContract.Modifier*</c>.</param>
/// <param name="Count">How often.</param>
public sealed record KeyInput(string Key, uint Action, uint Modifiers, int Count)
{
    /// <summary>Reads the words of a caller, which are the same in every front end.</summary>
    /// <param name="key">The name of the key.</param>
    /// <param name="action">press, release or tap, a press and a release; tap when it is null.</param>
    /// <param name="modifiers">control, shift and alt, joined by a plus; none when it is null.</param>
    /// <param name="count">How often; once when it is null.</param>
    /// <exception cref="UsageException">A word is none of these.</exception>
    public static KeyInput Read(string key, string? action, string? modifiers, int? count)
        => new(key, ActionOf(action), ModifiersOf(modifiers), count ?? 1);

    private static uint ActionOf(string? word) => word switch
    {
        null or "tap" => DevBridgeContract.KeyPressAndRelease,
        "press" => DevBridgeContract.KeyPress,
        "release" => DevBridgeContract.KeyRelease,
        _ => throw new UsageException($"the action of a key is tap, press or release, not \"{word}\""),
    };

    private static uint ModifiersOf(string? words)
    {
        uint modifiers = 0;
        foreach (string word in words?.Split('+') ?? [])
        {
            modifiers |= word.ToLowerInvariant() switch
            {
                "shift" => DevBridgeContract.ModifierShift,
                "control" or "ctrl" => DevBridgeContract.ModifierControl,
                "alt" => DevBridgeContract.ModifierAlt,
                _ => throw new UsageException(
                    $"modifiers are control, shift and alt, joined by a plus, not \"{words}\""),
            };
        }

        return modifiers;
    }
}
