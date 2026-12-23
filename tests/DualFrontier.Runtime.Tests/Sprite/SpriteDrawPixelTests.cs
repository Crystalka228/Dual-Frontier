using System.Numerics;
using AwesomeAssertions;
using DualFrontier.Runtime.Sprite;
using Xunit;
using BatchSprite = DualFrontier.Runtime.Sprite.Sprite;

namespace DualFrontier.Runtime.Tests.Sprite;

/// <summary>
/// What the GPU draws from a sprite batch, read back as pixels. A wrong first index, index count or
/// vertex offset raises no error: the draw reads other vertices of the slot, so only the picture
/// shows it.
/// </summary>
public sealed class SpriteDrawPixelTests
{
    private const uint Red = 0xFF0000FF;
    private const uint Green = 0xFF00FF00;
    private const uint Blue = 0xFFFF0000;
    private const uint Black = 0xFF000000;

    private static readonly Vector2 OutsideTheTarget = new(10f, 10f);

    [RequiresVulkanFact]
    public void Every_atlas_group_draws_its_own_sprites()
    {
        using var target = new OffscreenSpriteTarget();
        using SpriteRenderer renderer = target.CreateRenderer(maxSpritesPerFrame: 100);
        Vector2 left = new(-0.5f, 0f);
        Vector2 middle = new(0f, 0f);
        Vector2 right = new(0.5f, 0f);

        uint[] pixels = target.Draw(renderer, new[]
        {
            Mark(target.CreateTexture(255, 0, 0), left),
            Mark(target.CreateTexture(0, 255, 0), middle),
            Mark(target.CreateTexture(0, 0, 255), right),
        });

        OffscreenSpriteTarget.PixelAt(pixels, left).Should().Be(Red, "the first group draws from vertex 0");
        OffscreenSpriteTarget.PixelAt(pixels, middle).Should().Be(Green, "the second group draws its own vertices");
        OffscreenSpriteTarget.PixelAt(pixels, right).Should().Be(Blue, "the third group draws its own vertices");
    }

    [RequiresVulkanFact]
    public void A_batch_beyond_the_index_buffer_draws_both_ends_of_every_span()
    {
        const int redCount = 12_000;
        const int greenCount = 21_000;
        int span = SpriteIndexBuffer.MaxUint16Quads;
        using var target = new OffscreenSpriteTarget();
        using SpriteRenderer renderer = target.CreateRenderer(maxSpritesPerFrame: redCount + greenCount);

        int[] redMarks = { 0, span - 1, span, redCount - 1 };
        int[] greenMarks = { 0, span - 1, span, 2 * span - 1, 2 * span, greenCount - 1 };
        var sprites = new List<BatchSprite>(redCount + greenCount);
        AddGroup(sprites, target.CreateTexture(255, 0, 0), redCount, redMarks, y: -0.5f);
        AddGroup(sprites, target.CreateTexture(0, 255, 0), greenCount, greenMarks, y: 0.5f);

        uint[] pixels = target.Draw(renderer, sprites);

        for (int i = 0; i < redMarks.Length; i++)
        {
            OffscreenSpriteTarget.PixelAt(pixels, MarkPosition(i, -0.5f)).Should().Be(
                Red, $"sprite {redMarks[i]} of the first group is drawn");
        }
        for (int i = 0; i < greenMarks.Length; i++)
        {
            OffscreenSpriteTarget.PixelAt(pixels, MarkPosition(i, 0.5f)).Should().Be(
                Green, $"sprite {greenMarks[i]} of the second group is drawn");
        }
    }

    // Within one batch later groups paint over a draw that covers too many quads. The vertices a
    // former batch left in the slot are what such a draw shows, so the batch after it is read.
    [RequiresVulkanFact]
    public void A_batch_draws_nothing_the_batch_before_left_in_its_slot()
    {
        using var target = new OffscreenSpriteTarget();
        using SpriteRenderer renderer = target.CreateRenderer(maxSpritesPerFrame: 100);
        SpriteTexture red = target.CreateTexture(255, 0, 0);
        Vector2 left = new(-0.5f, 0f);
        Vector2 right = new(0.5f, 0f);
        target.Draw(renderer, new[] { Mark(red, left), Mark(red, right) });

        uint[] pixels = target.Draw(renderer, new[] { Mark(red, left) });

        OffscreenSpriteTarget.PixelAt(pixels, left).Should().Be(Red, "the batch holds this sprite");
        OffscreenSpriteTarget.PixelAt(pixels, right).Should().Be(Black, "the batch does not hold this one");
    }

    private static void AddGroup(
        List<BatchSprite> sprites, SpriteTexture texture, int count, int[] marks, float y)
    {
        for (int i = 0; i < count; i++)
        {
            int mark = Array.IndexOf(marks, i);
            sprites.Add(Mark(texture, mark < 0 ? OutsideTheTarget : MarkPosition(mark, y)));
        }
    }

    private static Vector2 MarkPosition(int mark, float y) => new(-0.75f + mark * 0.25f, y);

    private static BatchSprite Mark(SpriteTexture texture, Vector2 position)
        => new(texture, AtlasRegion.Full, new SpriteTransform(
            Position: position,
            Scale: new Vector2(0.15f, 0.15f),
            Rotation: 0f,
            TintRgba: SpriteVertex.WhiteTint));
}
