using System.IO.Compression;
using AwesomeAssertions;
using DualFrontier.Core.Interop;
using DualFrontier.Runtime.Ui;
using Xunit;

namespace DualFrontier.Runtime.Tests.Ui;

/// <summary>The glyph atlas of the repository has what the game writes, and a damaged one is refused.</summary>
public sealed class UiAtlasTests : IDisposable
{
    private const string Letters =
        "ABCXYZabcxyz0123456789 !\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~" +
        "ÀÉÎÕÜßàéîõüÿ×÷°©" +
        "АБВЭЮЯабвэюяЁёҐґЄєІіЇї" +
        "«»‘’‚“”„–—−…•№←↑→↓\u00A0";

    private readonly TempDirectory _directory = new();

    public static TheoryData<int> Faces { get; } = new(Enum.GetValues<UiFont>().Select(font => (int)font));

    public void Dispose() => _directory.Dispose();

    [Theory]
    [MemberData(nameof(Faces))]
    public void Every_face_has_every_letter_the_game_writes(int font)
    {
        UiFace face = UiFiles.Fonts.Of((UiFont)font);
        int box = Glyph(face, "中");

        string missing = string.Concat(Letters.Where(letter => Glyph(face, letter.ToString()) == box));

        missing.Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(Faces))]
    public void What_a_face_does_not_have_is_a_box_that_can_be_seen(int font)
    {
        UiFace face = UiFiles.Fonts.Of((UiFont)font);

        ref readonly UiGlyph box = ref face[Glyph(face, "中")];

        box.Width.Should().BeGreaterThan(0.4f);
        box.Height.Should().BeGreaterThan(face.CapitalHeight);
        box.Advance.Should().BeGreaterThan(0.5f);
    }

    [Fact]
    public void The_title_face_shows_capitals_for_small_letters()
    {
        UiFace title = UiFiles.Fonts.Of(UiFont.Title);

        Glyph(title, "м").Should().Be(Glyph(title, "М"));
        Glyph(UiFiles.Fonts.Of(UiFont.Text), "м").Should().NotBe(Glyph(UiFiles.Fonts.Of(UiFont.Text), "М"));
    }

    [Fact]
    public void Texels_are_as_many_as_the_size_says()
    {
        UiAtlas atlas = UiAtlas.Load(UiFiles.Atlas);

        atlas.Texels.Should().HaveCount(atlas.Width * atlas.Height);
        atlas.Texels.Should().Contain(0).And.Contain(byte.MaxValue);
    }

    [Theory]
    [InlineData(0, "empty")]
    [InlineData(5, "cut in the header")]
    [InlineData(300, "cut in the first face")]
    [InlineData(400_000, "cut in the texels")]
    public void A_cut_file_is_refused(int length, string where)
    {
        byte[] whole = File.ReadAllBytes(UiFiles.Atlas);

        Action read = () => UiAtlas.Load(Write(whole[..length]));

        read.Should().Throw<CannotStartException>(where).WithMessage("*damaged*");
    }

    [Theory]
    [InlineData(0, "the mark at its beginning")]
    [InlineData(4, "the version")]
    [InlineData(6, "the number of faces")]
    [InlineData(500_000, "a texel")]
    [InlineData(-1, "the checksum")]
    public void A_file_with_a_wrong_byte_is_refused(int at, string what)
    {
        byte[] bytes = File.ReadAllBytes(UiFiles.Atlas);
        bytes[at < 0 ? bytes.Length + at : at] ^= 0x10;

        Action read = () => UiAtlas.Load(Write(bytes));

        read.Should().Throw<CannotStartException>(what).WithMessage("*damaged*");
    }

    /// <summary>
    /// A file that is whole and holds a number that points outside: read as it is, it would show other glyphs or end the
    /// game when the letter is first drawn. The places are those of the first face.
    /// </summary>
    [Theory]
    [InlineData("the cell of a glyph")]
    [InlineData("the glyph of a character")]
    [InlineData("the left class of a glyph")]
    [InlineData("the right class of a glyph")]
    public void A_number_that_points_outside_is_refused(string which)
    {
        const int Header = 16, FaceHeader = 20, Glyph = 16, Character = 4;
        byte[] bytes = File.ReadAllBytes(UiFiles.Atlas);
        using var unpacked = new MemoryStream();
        using (var packed = new ZLibStream(new MemoryStream(bytes[Header..]), CompressionMode.Decompress))
        {
            packed.CopyTo(unpacked);
        }
        byte[] body = unpacked.ToArray();
        int glyphs = BitConverter.ToUInt16(body, 12);
        int behindTheGlyphs = FaceHeader + (glyphs * Glyph);
        int classes = behindTheGlyphs + (BitConverter.ToUInt16(body, 14) * Character);

        // An unchanged body is read, so what is refused below is the number.
        UiAtlas.Load(Write([.. bytes[..Header], .. Packed(body)])).Texels.Should().NotBeEmpty();
        switch (which)
        {
            case "the cell of a glyph":
                BitConverter.TryWriteBytes(body.AsSpan(FaceHeader + (5 * Glyph)), (ushort)4096).Should().BeTrue();
                break;
            case "the glyph of a character":
                BitConverter.TryWriteBytes(body.AsSpan(behindTheGlyphs + 2), (ushort)glyphs).Should().BeTrue();
                break;
            case "the left class of a glyph":
                body[classes + 5] = body[16];
                break;
            default:
                body[classes + glyphs + 5] = body[18];
                break;
        }

        Action read = () => UiAtlas.Load(Write([.. bytes[..Header], .. Packed(body)]));

        read.Should().Throw<CannotStartException>().WithMessage("*damaged*")
            .WithInnerException<InvalidDataException>().WithMessage("*points outside*");

        static byte[] Packed(byte[] body)
        {
            using var packed = new MemoryStream();
            using (var packer = new ZLibStream(packed, CompressionLevel.Fastest))
            {
                packer.Write(body);
            }
            return packed.ToArray();
        }
    }

    [Fact]
    public void A_size_no_card_takes_is_refused_before_memory_is_taken()
    {
        byte[] bytes = File.ReadAllBytes(UiFiles.Atlas);
        bytes.AsSpan(8, 4).Fill(0xFF);

        Action read = () => UiAtlas.Load(Write(bytes));

        read.Should().Throw<CannotStartException>().WithMessage("*damaged*");
    }

    [Fact]
    public void A_missing_file_is_named()
    {
        string path = _directory.File("none.dfatlas");

        Action read = () => UiAtlas.Load(path);

        read.Should().Throw<CannotStartException>().WithMessage($"*incomplete*{path}*");
    }

    private static int Glyph(UiFace face, string character)
    {
        int at = 0;
        return face.Next(character, ref at);
    }

    private string Write(byte[] bytes)
    {
        string path = _directory.File("test.dfatlas");
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
