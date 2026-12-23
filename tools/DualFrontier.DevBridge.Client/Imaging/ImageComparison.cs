using System;

namespace DualFrontier.DevBridge.Client.Imaging;

/// <summary>What two pictures differ by.</summary>
public sealed record ImageComparison(
    int ReferenceWidth,
    int ReferenceHeight,
    int ActualWidth,
    int ActualHeight,
    long DifferentPixels,
    int GreatestDifference,
    PixelBox? Box,
    FrameImage? Difference)
{
    public bool SizesDiffer => ReferenceWidth != ActualWidth || ReferenceHeight != ActualHeight;

    /// <param name="maxDifferentPixels">How many pixels may differ by more than the tolerance.</param>
    public bool Matches(long maxDifferentPixels) => !SizesDiffer && DifferentPixels <= maxDifferentPixels;

    /// <summary>A sentence for a person.</summary>
    public string Summary => SizesDiffer
        ? $"the sizes differ: {ReferenceWidth}x{ReferenceHeight} expected, {ActualWidth}x{ActualHeight} seen"
        : DifferentPixels == 0
            ? $"no pixel differs beyond the tolerance (greatest difference {GreatestDifference})"
            : $"{DifferentPixels} pixels differ, greatest difference {GreatestDifference}, inside {Box}";

    /// <summary>
    /// Compares two pictures; a pixel differs when one of its channels is further apart than
    /// <paramref name="tolerance"/>, 0 to 255.
    /// </summary>
    public static ImageComparison Compare(FrameImage reference, FrameImage actual, int tolerance)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tolerance);
        if (reference.Width != actual.Width || reference.Height != actual.Height)
        {
            return new ImageComparison(
                reference.Width, reference.Height, actual.Width, actual.Height, 0, 0, null, null);
        }

        byte[] picture = new byte[reference.Rgb.Length];
        long different = 0;
        int greatest = 0;
        int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
        for (int y = 0, at = 0; y < reference.Height; y++)
        {
            for (int x = 0; x < reference.Width; x++, at += 3)
            {
                byte[] a = reference.Rgb, b = actual.Rgb;
                int apart = Math.Max(
                    Math.Abs(a[at] - b[at]), Math.Max(Math.Abs(a[at + 1] - b[at + 1]), Math.Abs(a[at + 2] - b[at + 2])));
                greatest = Math.Max(greatest, apart);
                if (apart > tolerance)
                {
                    different++;
                    left = Math.Min(left, x);
                    top = Math.Min(top, y);
                    right = Math.Max(right, x);
                    bottom = Math.Max(bottom, y);
                    (picture[at], picture[at + 1], picture[at + 2]) = (255, 0, 255);
                }
                else
                {
                    // The reference, dimmed, so the marked pixels can be placed.
                    byte grey = (byte)((a[at] + a[at + 1] + a[at + 2]) / 12);
                    (picture[at], picture[at + 1], picture[at + 2]) = (grey, grey, grey);
                }
            }
        }

        return new ImageComparison(
            reference.Width,
            reference.Height,
            actual.Width,
            actual.Height,
            different,
            greatest,
            different == 0 ? null : new PixelBox(left, top, right - left + 1, bottom - top + 1),
            different == 0 ? null : FrameImage.FromRgb(reference.Width, reference.Height, picture));
    }
}
