namespace DualFrontier.Runtime.Graphics;

/// <summary>
/// One picture of the window, as the display showed it. It shares nothing with the GPU or with the
/// capture that made it, so any thread may keep it.
/// </summary>
/// <param name="Width">Pixels in a row.</param>
/// <param name="Height">Rows, the top one first.</param>
/// <param name="PixelsRgba8">Red, green, blue and an opaque alpha for every pixel, with no gap between rows.</param>
/// <param name="FrameNumber">
/// Which drawn frame this is, counted by the capture from 1. Two pictures with one number are the same frame.
/// </param>
public sealed record CapturedFrame(int Width, int Height, byte[] PixelsRgba8, long FrameNumber);
