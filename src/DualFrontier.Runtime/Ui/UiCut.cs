namespace DualFrontier.Runtime.Ui;

/// <summary>How far the cut of a corner runs along each edge; zero leaves the corner whole.</summary>
public readonly record struct UiCut(float TopLeft, float BottomRight);
