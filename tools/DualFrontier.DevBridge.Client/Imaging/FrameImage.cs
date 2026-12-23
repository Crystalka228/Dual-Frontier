using System;
using System.IO;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.Runtime.Assets;
namespace DualFrontier.DevBridge.Client.Imaging;

/// <summary>
/// A picture as red, green and blue bytes, top row first. The fourth byte of a pixel of the engine
/// means nothing and is not kept, so a file never looks transparent where the window was not.
/// </summary>
public sealed class FrameImage
{
    private FrameImage(int width, int height, byte[] rgb, long? tick, long? frameIndex)
    {
        Width = width;
        Height = height;
        Rgb = rgb;
        Tick = tick;
        FrameIndex = frameIndex;
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>Three bytes a pixel, no gap between rows. Not to be changed.</summary>
    public byte[] Rgb { get; }

    /// <summary>Ticks finished when the engine drew it; null for a picture read from a file.</summary>
    public long? Tick { get; }

    /// <summary>Frames drawn before it; null for a picture read from a file.</summary>
    public long? FrameIndex { get; }

    public static FrameImage FromRgb(int width, int height, byte[] rgb)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (rgb.Length != (long)width * height * 3)
        {
            throw new ArgumentException($"{rgb.Length} bytes are not {width}x{height} pixels of 3 bytes.", nameof(rgb));
        }

        return new FrameImage(width, height, rgb, null, null);
    }

    /// <summary>The pixels as <c>DF_DEVBRIDGE_OP_FRAME_CAPTURE</c> answers them.</summary>
    /// <exception cref="InvalidDataException">The head and the pixels do not fit together.</exception>
    public static FrameImage FromContract(in DevBridgeFrame head, ReadOnlySpan<byte> pixels)
    {
        bool blueFirst = head.Format switch
        {
            DevBridgeContract.FormatBgra8Srgb => true,
            DevBridgeContract.FormatRgba8Srgb => false,
            _ => throw new InvalidDataException($"unknown pixel format {head.Format}"),
        };
        if (head.Width == 0 || head.Height == 0 || head.RowBytes < (ulong)head.Width * 4
            || (ulong)head.RowBytes * head.Height != (ulong)pixels.Length)
        {
            throw new InvalidDataException(
                $"a picture of {head.Width}x{head.Height} with {head.RowBytes} bytes a row does not have {pixels.Length} bytes");
        }

        int width = (int)head.Width;
        int height = (int)head.Height;
        byte[] rgb = new byte[width * height * 3];
        int target = 0;
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<byte> row = pixels.Slice(y * (int)head.RowBytes, width * 4);
            for (int x = 0; x < row.Length; x += 4)
            {
                rgb[target++] = row[blueFirst ? x + 2 : x];
                rgb[target++] = row[x + 1];
                rgb[target++] = row[blueFirst ? x : x + 2];
            }
        }

        return new FrameImage(width, height, rgb, head.Tick, head.FrameIndex);
    }

    public byte[] ToPng() => PngEncoder.EncodeRgb8(Width, Height, Rgb);

    /// <summary>Writes the PNG beside the target and moves it there, so a reader never sees half a file.</summary>
    public void SavePng(string path)
    {
        string full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        string partial = full + ".partial";
        File.WriteAllBytes(partial, ToPng());
        File.Move(partial, full, overwrite: true);
    }

    /// <exception cref="PngDecoderException">Not a PNG this decoder reads.</exception>
    public static FrameImage LoadPng(string path)
    {
        PngImage image = PngDecoder.DecodeFile(path);
        byte[] rgb = new byte[image.Width * image.Height * 3];
        for (int source = 0, target = 0; target < rgb.Length; source += 4, target += 3)
        {
            rgb[target] = image.PixelsRgba8[source];
            rgb[target + 1] = image.PixelsRgba8[source + 1];
            rgb[target + 2] = image.PixelsRgba8[source + 2];
        }

        return new FrameImage(image.Width, image.Height, rgb, null, null);
    }
}
