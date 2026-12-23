using System;
using System.Globalization;
using DualFrontier.Core.Interop.DevBridge;

namespace DualFrontier.DevBridge.Client;

/// <summary>
/// What a caller may ask for, one value for every front end. An argument outside is refused before the engine
/// is asked, so the answer is the same whether an engine runs or not, and nothing of the run changes.
/// </summary>
public static class Limits
{
    /// <summary>Entities listed when the caller does not say how many.</summary>
    public const int DefaultEntities = 20;

    /// <summary>Lines of the log given when the caller does not say how many.</summary>
    public const int DefaultLogLines = 40;

    /// <summary>How long an engine has to end after it was asked to, when the caller does not say.</summary>
    public static readonly TimeSpan DefaultQuitTimeout = TimeSpan.FromSeconds(60);

    /// <summary>The ticks of one step; the engine refuses more.</summary>
    public static WholeNumber StepTicks { get; } = new(1, (int)DevBridgeContract.MaxStepTicks);

    /// <summary>How often a key or a button is sent at once; the engine refuses more.</summary>
    public static WholeNumber InputCount { get; } = new(1, (int)DevBridgeContract.MaxInputCount);

    /// <summary>The notches of the wheel at once, up or down; 0 is none and is refused apart.</summary>
    public static WholeNumber WheelNotches { get; } =
        new(-(int)DevBridgeContract.MaxInputCount, (int)DevBridgeContract.MaxInputCount);

    /// <summary>A place in the window, in pixels. Only the engine knows how large its window is, and refuses more.</summary>
    public static WholeNumber Pixel { get; } = new(0);

    /// <summary>
    /// The entities of one answer. The bridge itself has no limit but the size of a message; this one is for
    /// the reader, and an offset leads to the rest.
    /// </summary>
    public static WholeNumber Entities { get; } = new(1, 1000);

    /// <summary>The lines of one answer. The whole log is the file <c>engine.log</c> of the run.</summary>
    public static WholeNumber LogLines { get; } = new(1, 1000);

    /// <summary>The entities to pass over.</summary>
    public static WholeNumber Offset { get; } = new(0);

    /// <summary>How far apart a channel of two pixels may be.</summary>
    public static WholeNumber Tolerance { get; } = new(0, 255);

    /// <summary>How many pixels may differ by more than the tolerance.</summary>
    public static WholeNumber DifferentPixels { get; } = new(0);

    /// <summary>A time to wait.</summary>
    public static WholeNumber Seconds { get; } = new(1);

    /// <summary>Lets a zoom through that the camera can have, and null.</summary>
    /// <exception cref="UsageException">It is 0 or less.</exception>
    public static float? Zoom(string name, float? zoom)
        => zoom is <= 0
            ? throw new UsageException($"{name} is a number above 0, not {zoom.Value.ToString(CultureInfo.InvariantCulture)}")
            : zoom;
}
