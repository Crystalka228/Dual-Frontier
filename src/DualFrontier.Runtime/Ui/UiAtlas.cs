using System.IO.Compression;
using DualFrontier.Core.Interop;

namespace DualFrontier.Runtime.Ui;

/// <summary>
/// The file with the glyphs of all faces, which tools/font-atlas bakes. A texel is the distance to the outline of
/// its glyph.
/// </summary>
internal sealed class UiAtlas
{
    private const uint Magic = 0x41554644;
    private const ushort Version = 1;

    // What every device of Vulkan can hold in one image.
    private const int MaxSide = 4096;

    private UiAtlas(UiFonts fonts, byte[] texels, int width, int height, float distanceRange)
    {
        Fonts = fonts;
        Texels = texels;
        Width = width;
        Height = height;
        DistanceRange = distanceRange;
    }

    public UiFonts Fonts { get; }

    /// <summary>One byte for each texel, row by row.</summary>
    public byte[] Texels { get; }
    public int Width { get; }
    public int Height { get; }

    /// <summary>Texels of distance between the lowest and the highest value.</summary>
    public float DistanceRange { get; }

    /// <exception cref="CannotStartException">The file is missing, cut, damaged or of another version.</exception>
    public static UiAtlas Load(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        try
        {
            using FileStream file = File.OpenRead(path);
            return Read(file);
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
        {
            throw new CannotStartException(
                $"the game is damaged: its font file '{path}' is cut or of another version",
                CannotStartException.UnpackAgain, inner: ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new CannotStartException(
                $"the game is incomplete: its font file '{path}' is missing or cannot be read",
                CannotStartException.UnpackAgain, inner: ex);
        }
    }

    private static UiAtlas Read(Stream file)
    {
        using BinaryReader header = new(file);
        if (header.ReadUInt32() != Magic || header.ReadUInt16() != Version)
        {
            throw new InvalidDataException($"This is no glyph atlas of version {Version}.");
        }
        UiFace[] faces = new UiFace[header.ReadUInt16()];
        if (faces.Length != Enum.GetValues<UiFont>().Length)
        {
            throw new InvalidDataException("The faces are not those the game names.");
        }
        int width = header.ReadUInt16();
        int height = header.ReadUInt16();
        float distanceRange = header.ReadSingle();
        if (width is 0 or > MaxSide || height is 0 or > MaxSide)
        {
            throw new InvalidDataException("The atlas has no size a graphics card takes.");
        }

        using BufferedStream body = new(new ZLibStream(file, CompressionMode.Decompress), 1 << 16);
        using BinaryReader reader = new(body);
        for (int i = 0; i < faces.Length; i++)
        {
            faces[i] = UiFace.Read(reader, width, height);
        }
        byte[] texels = new byte[width * height];
        body.ReadExactly(texels);

        // Asking for more makes the decompressor compare its checksum.
        if (body.ReadByte() >= 0)
        {
            throw new InvalidDataException("The file holds more than an atlas.");
        }
        return new UiAtlas(new UiFonts(faces), texels, width, height, distanceRange);
    }
}
