namespace DualFrontier.Runtime.Ui;

/// <summary>
/// Something drawn over the sprites. It is asked to draw only when it has changed or the window has another
/// size; in between the last drawing is shown again.
/// </summary>
public interface IUiView
{
    /// <summary>Another number whenever <see cref="Draw"/> would draw something else. Read in every frame.</summary>
    ulong Revision { get; }

    void Draw(IUiCanvas canvas);
}
