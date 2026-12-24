namespace DualFrontier.Runtime.Ui;

/// <summary>A glyph: its cell around the pen on the baseline, and its place in the atlas.</summary>
internal struct UiGlyph
{
    /// <summary>In parts of the font size. A glyph without a width leaves no ink.</summary>
    public float Left, Top, Width, Height, Advance;

    /// <summary>65535 is the whole width or height of the atlas.</summary>
    public ushort AtlasLeft, AtlasTop, AtlasRight, AtlasBottom;
}

/// <summary>One font of one weight. Lengths are in parts of the font size, so one atlas serves every size.</summary>
internal sealed class UiFace
{
    /// <summary>No glyph, as before the first letter of a line.</summary>
    public const int None = -1;

    /// <summary>The empty box that stands for the characters in a row that the face does not have.</summary>
    public const int Box = 0;

    private readonly UiGlyph[] _glyphs;
    private readonly ushort[] _glyphOf;
    private readonly byte[] _leftClass;
    private readonly byte[] _rightClass;
    private readonly float[] _kerning;
    private readonly int _rightClasses;

    private UiFace(
        UiGlyph[] glyphs, ushort[] glyphOf, byte[] leftClass, byte[] rightClass, float[] kerning, int rightClasses,
        float sharedHeight, float capitalHeight)
    {
        _glyphs = glyphs;
        _glyphOf = glyphOf;
        _leftClass = leftClass;
        _rightClass = rightClass;
        _kerning = kerning;
        _rightClasses = rightClasses;
        SharedHeight = sharedHeight;
        CapitalHeight = capitalHeight;
    }

    /// <summary>The height of the small letters, or of the capitals in a face without small ones.</summary>
    public float SharedHeight { get; }

    public float CapitalHeight { get; }

    public ref readonly UiGlyph this[int glyph] => ref _glyphs[glyph];

    public int IndexOf(char character) => character < _glyphOf.Length ? _glyphOf[character] : Box;

    /// <summary>
    /// The glyph of the character at <paramref name="at"/>, which moves behind it. White space the face does not
    /// have is a space: text of others holds tabs and line ends. All other characters in a row that it does not have
    /// are one box together, so that a name with a word in another script or with an emoji, which is often several
    /// characters, can still be read.
    /// </summary>
    public int Next(ReadOnlySpan<char> text, ref int at)
    {
        char character = text[at++];
        if (!IsMissing(character))
        {
            int glyph = IndexOf(character);
            return glyph != Box ? glyph : IndexOf(' ');
        }
        while (at < text.Length && IsMissing(text[at]))
        {
            at++;
        }
        return Box;
    }

    public float KerningOf(int left, int right)
        => left == None ? 0f : _kerning[_leftClass[left] * _rightClasses + _rightClass[right]];

    /// <summary>Reads one face as tools/font-atlas/bake_atlas.py packs it.</summary>
    /// <exception cref="InvalidDataException">A number in it points outside.</exception>
    public static UiFace Read(BinaryReader reader, int atlasWidth, int atlasHeight)
    {
        float texelsPerEm = reader.ReadSingle();
        float sharedHeight = reader.ReadSingle();
        float capitalHeight = reader.ReadSingle();
        UiGlyph[] glyphs = new UiGlyph[reader.ReadUInt16()];
        int characters = reader.ReadUInt16();
        int leftClasses = reader.ReadUInt16();
        int rightClasses = reader.ReadUInt16();

        for (int i = 0; i < glyphs.Length; i++)
        {
            glyphs[i] = ReadGlyph(reader, texelsPerEm, atlasWidth, atlasHeight);
        }

        ushort[] glyphOf = new ushort[char.MaxValue + 1];
        int last = 0;
        for (int i = 0; i < characters; i++)
        {
            last = reader.ReadUInt16();
            ushort glyph = reader.ReadUInt16();
            Require(glyph < glyphs.Length);
            glyphOf[last] = glyph;
        }
        // The file lists the characters in rising order.
        Array.Resize(ref glyphOf, last + 1);
        Require(glyphOf.Length > ' ' && glyphOf[' '] != Box);

        byte[] leftClass = ReadClasses(reader, glyphs.Length, leftClasses);
        byte[] rightClass = ReadClasses(reader, glyphs.Length, rightClasses);
        float[] kerning = new float[leftClasses * rightClasses];
        for (int i = 0; i < kerning.Length; i++)
        {
            kerning[i] = reader.ReadInt16() / 1000f;
        }
        return new UiFace(glyphs, glyphOf, leftClass, rightClass, kerning, rightClasses, sharedHeight, capitalHeight);
    }

    private bool IsMissing(char character) => IndexOf(character) == Box && !char.IsWhiteSpace(character);

    private static UiGlyph ReadGlyph(BinaryReader reader, float texelsPerEm, int atlasWidth, int atlasHeight)
    {
        int x = reader.ReadUInt16();
        int y = reader.ReadUInt16();
        int width = reader.ReadUInt16();
        int height = reader.ReadUInt16();
        int left = reader.ReadInt16();
        int top = reader.ReadInt16();
        Require(x + width <= atlasWidth && y + height <= atlasHeight);
        return new UiGlyph
        {
            Left = left / texelsPerEm,
            Top = top / texelsPerEm,
            Width = width / texelsPerEm,
            Height = height / texelsPerEm,
            Advance = reader.ReadSingle(),
            AtlasLeft = ToUnorm(x, atlasWidth),
            AtlasTop = ToUnorm(y, atlasHeight),
            AtlasRight = ToUnorm(x + width, atlasWidth),
            AtlasBottom = ToUnorm(y + height, atlasHeight),
        };
    }

    private static byte[] ReadClasses(BinaryReader reader, int glyphs, int classes)
    {
        byte[] numbers = new byte[glyphs];
        reader.BaseStream.ReadExactly(numbers);
        foreach (byte number in numbers)
        {
            Require(number < classes);
        }
        return numbers;
    }

    private static ushort ToUnorm(int texel, int size) => (ushort)MathF.Round(texel * (float)ushort.MaxValue / size);

    private static void Require(bool holds)
    {
        if (!holds)
        {
            throw new InvalidDataException("A number of a face points outside.");
        }
    }
}
