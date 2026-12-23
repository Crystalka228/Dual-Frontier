using AwesomeAssertions;
using DualFrontier.Core.Interop;
using DualFrontier.Runtime.Assets;
using DualFrontier.Runtime.Graphics;
using Xunit;

namespace DualFrontier.Runtime.Tests.Assets;

/// <summary>
/// The asset root and the paths in it. The pictures are written here, so that no file of the game is needed.
/// Alone, because one test moves the working directory of the process.
/// </summary>
[Collection(ConsoleErrorCollection.Name)]
public sealed class AssetManagerTests : IDisposable
{
    private readonly TempDirectory _temporary = new();

    public void Dispose() => _temporary.Dispose();

    [Fact]
    public void Constructor_NonexistentDirectory_Throws()
    {
        string fake = Path.Combine(_temporary.Path, "nonexistent");
        Action act = () => new AssetManager(fake);
        act.Should().Throw<CannotStartException>().WithMessage($"the game is incomplete*{fake}*; unpack the game again");
    }

    [Fact]
    public void ARelativeRoot_IsLookedForFromTheProgramUpwards_AndOnlyTheOneWithShadersCounts()
    {
        string program = Directory.CreateDirectory(Path.Combine(_temporary.Path, "game", "bin")).FullName;
        string right = Path.Combine(_temporary.Path, "assets");
        Directory.CreateDirectory(Path.Combine(right, "shaders"));
        Directory.CreateDirectory(Path.Combine(_temporary.Path, "game", "assets"));

        AssetManager.Locate("assets", program).Should().Be(right);
    }

    [Fact]
    public void ARelativeRootThatIsNowhere_IsAnsweredWithEveryPlaceThatWasLookedAt()
    {
        string program = Directory.CreateDirectory(Path.Combine(_temporary.Path, "bin")).FullName;
        string root = "df-" + Guid.NewGuid().ToString("N");

        Action act = () => AssetManager.Locate(root, program);

        act.Should().Throw<CannotStartException>()
            .WithMessage($"the game is incomplete: its folder '{Path.Combine(root, "shaders")}' is missing*")
            .WithMessage($"*{Path.Combine(program, root, "shaders")}, {Path.Combine(_temporary.Path, root, "shaders")}, *");
    }

    [Fact]
    public void TheWorkingDirectory_IsNotAPlaceToLook()
    {
        string root = "df-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(Path.Combine(_temporary.Path, root, "shaders"));
        string before = Environment.CurrentDirectory;
        Environment.CurrentDirectory = _temporary.Path;
        try
        {
            Action act = () => new AssetManager(root);

            act.Should().Throw<CannotStartException>().Which.Message.Should().NotContain(_temporary.Path);
        }
        finally
        {
            Environment.CurrentDirectory = before;
        }
    }

    [Fact]
    public void TheShadersOfTheGame_AreRead()
    {
        string shaders = Path.Combine(AssetManager.Locate("assets", from: null), "shaders");
        string[] files = Directory.GetFiles(shaders, "*.spv");

        files.Should().NotBeEmpty();
        files.Should().AllSatisfy(file => VulkanShaderModule.ReadShader(file).Should().Equal(File.ReadAllBytes(file)));
    }

    /// <summary>A cut module is whole words and has its header; only the walk over its instructions shows it.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(19)]
    [InlineData(20)]
    [InlineData(400)]
    [InlineData(401)]
    [InlineData(-4)]
    [InlineData(-1)]
    public void ACutShader_IsADamagedGame(int length)
    {
        byte[] whole = File.ReadAllBytes(
            Path.Combine(AssetManager.Locate("assets", from: null), "shaders", "sprite.vert.spv"));
        string shader = Path.Combine(_temporary.Path, "cut.spv");
        File.WriteAllBytes(shader, whole[..(length < 0 ? whole.Length + length : length)]);

        Action act = () => VulkanShaderModule.ReadShader(shader);

        act.Should().Throw<CannotStartException>().WithMessage($"the game is damaged*{shader}*; unpack the game again");
    }

    [Fact]
    public void AFileThatIsNoShader_IsADamagedGame()
    {
        // Whole in every other way, so that only the first word tells.
        byte[] other = File.ReadAllBytes(
            Path.Combine(AssetManager.Locate("assets", from: null), "shaders", "sprite.vert.spv"));
        other[0] ^= 0xFF;
        string shader = Path.Combine(_temporary.Path, "other.spv");
        File.WriteAllBytes(shader, other);

        Action act = () => VulkanShaderModule.ReadShader(shader);

        act.Should().Throw<CannotStartException>().WithMessage("*no shader*");
    }

    [Fact]
    public void AMissingShader_IsAMissingFileOfTheGame()
    {
        string shader = Path.Combine(_temporary.Path, "shaders", "sprite.vert.spv");

        Action act = () => VulkanShaderModule.ReadShader(shader);

        act.Should().Throw<CannotStartException>().WithMessage($"the game is incomplete*{shader}*; unpack the game again");
    }

    [Fact]
    public void Constructor_NullPath_Throws()
    {
        Action act = () => new AssetManager(null!);
        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void LoadPng_ValidPath_ReturnsImage()
    {
        WriteSyntheticPng(Path.Combine(_temporary.Path, "test.png"), 2, 2);
        using var assets = new AssetManager(_temporary.Path);
        PngImage image = assets.LoadPng(new AssetPath("test.png"));
        image.Width.Should().Be(2);
        image.Height.Should().Be(2);
        image.PixelsRgba8.Should().HaveCount(2 * 2 * 4);
    }

    [Fact]
    public void LoadPng_SamePathTwice_ReturnsCachedInstance()
    {
        WriteSyntheticPng(Path.Combine(_temporary.Path, "test.png"), 2, 2);
        using var assets = new AssetManager(_temporary.Path);
        PngImage first = assets.LoadPng(new AssetPath("test.png"));
        PngImage second = assets.LoadPng(new AssetPath("test.png"));
        ReferenceEquals(first, second).Should().BeTrue();
    }

    [Fact]
    public void LoadPng_MissingFile_ThrowsFileNotFound()
    {
        using var assets = new AssetManager(_temporary.Path);
        Action act = () => assets.LoadPng(new AssetPath("missing.png"));
        act.Should().Throw<FileNotFoundException>();
    }

    [Fact]
    public void LoadPng_PathTraversal_Throws()
    {
        using var assets = new AssetManager(_temporary.Path);
        Action act = () => assets.LoadPng(new AssetPath("../../etc/passwd"));
        act.Should().Throw<InvalidOperationException>().WithMessage("*escapes root*");
    }

    [Fact]
    public void ResolvePath_CaseVariantOfRoot_RejectedOnCaseSensitiveHost()
    {
        // Where case matters, ".../assetroot" is another directory than the root ".../AssetRoot".
        string root = Path.Combine(_temporary.Path, "AssetRoot");
        Directory.CreateDirectory(root);
        using var assets = new AssetManager(root);

        Action act = () => assets.ResolvePath(new AssetPath(Path.Combine("..", "assetroot", "secret.png")));

        if (OperatingSystem.IsWindows())
        {
            act.Should().NotThrow();
        }
        else
        {
            act.Should().Throw<InvalidOperationException>().WithMessage("*escapes root*");
        }
    }

    [Fact]
    public void ClearCache_NextLoadReDecodes()
    {
        WriteSyntheticPng(Path.Combine(_temporary.Path, "test.png"), 2, 2);
        using var assets = new AssetManager(_temporary.Path);
        PngImage first = assets.LoadPng(new AssetPath("test.png"));
        assets.ClearCache();
        PngImage second = assets.LoadPng(new AssetPath("test.png"));
        ReferenceEquals(first, second).Should().BeFalse();
        second.Width.Should().Be(2);
    }

    [Fact]
    public void LoadPng_NestedDirectory_Resolves()
    {
        string subdir = Path.Combine(_temporary.Path, "sprites");
        Directory.CreateDirectory(subdir);
        WriteSyntheticPng(Path.Combine(subdir, "pawn.png"), 4, 4);

        using var assets = new AssetManager(_temporary.Path);
        PngImage image = assets.LoadPng(new AssetPath("sprites/pawn.png"));
        image.Width.Should().Be(4);
        image.Height.Should().Be(4);
    }

    [Fact]
    public void Dispose_ClearsCache_SubsequentLoadThrows()
    {
        WriteSyntheticPng(Path.Combine(_temporary.Path, "test.png"), 2, 2);
        var assets = new AssetManager(_temporary.Path);
        assets.LoadPng(new AssetPath("test.png"));
        assets.Dispose();

        Action act = () => assets.LoadPng(new AssetPath("test.png"));
        act.Should().Throw<ObjectDisposedException>();
    }

    private static void WriteSyntheticPng(string path, int width, int height)
    {
        byte[] pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i + 0] = 100;
            pixels[i + 1] = 150;
            pixels[i + 2] = 200;
            pixels[i + 3] = 255;
        }
        byte[] png = SyntheticPng.Build(width, height, colorType: 6, pixels, filterType: 0);
        File.WriteAllBytes(path, png);
    }
}
