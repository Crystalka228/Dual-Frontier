namespace DualFrontier.Distribution.Tests.Published;

/// <summary>Which of the two folders a publish makes.</summary>
public enum PublishedKind
{
    /// <summary>dist/, the game as a player gets it.</summary>
    Player,

    /// <summary>dist-devbridge/, the same with the development bridge.</summary>
    WithTheBridge,
}
