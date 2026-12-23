namespace DualFrontier.DevBridge.Client.Runs;

/// <summary>What is compared: a reference file with another file, or with the picture of the window at a tick.</summary>
public sealed record PicturePair(string ReferencePath, string? ActualPath, long? Tick)
{
    public string Description
        => $"comparing {ActualPath ?? $"the picture of tick {Tick}"} with {ReferencePath}";

    /// <summary>The files alone: the same difference from one reference at a later tick is the same failure.</summary>
    public string Files => ActualPath is null ? ReferencePath : $"{ReferencePath}, {ActualPath}";
}
