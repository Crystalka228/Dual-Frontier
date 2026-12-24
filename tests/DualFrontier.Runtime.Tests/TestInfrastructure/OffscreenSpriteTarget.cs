using System.Numerics;
using DualFrontier.Runtime.Assets;
using DualFrontier.Runtime.Diagnostic;
using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Sprite;

namespace DualFrontier.Runtime.Tests;

/// <summary>Draws sprites through the real pipeline into an <see cref="OffscreenTarget"/>.</summary>
internal sealed class OffscreenSpriteTarget : IDisposable
{
    public const int Size = 64;

    private readonly OffscreenTarget _target;
    private readonly VulkanShaderModule _vertexShader;
    private readonly VulkanShaderModule _fragmentShader;
    private readonly SpriteDescriptorSetLayout _descriptorSetLayout;
    private readonly VulkanPipelineLayout _pipelineLayout;
    private readonly VulkanSpritePipeline _pipeline;
    private readonly List<SpriteTexture> _textures = new();

    public OffscreenSpriteTarget(
        VkFormatPublic format = VkFormatPublic.R8G8B8A8_UNorm, bool enableValidation = false)
    {
        _target = new OffscreenTarget(Size, Size, format, enableValidation);
        VulkanDevice device = _target.Device;
        _vertexShader = VulkanShaderModule.LoadFromFile(device, Repository.Shader("sprite.vert.spv"));
        _fragmentShader = VulkanShaderModule.LoadFromFile(device, Repository.Shader("sprite.frag.spv"));
        _descriptorSetLayout = new SpriteDescriptorSetLayout(device);
        _pipelineLayout = new VulkanPipelineLayout(
            device,
            descriptorSetLayouts: new[] { _descriptorSetLayout.Handle },
            pushConstantRanges: new[] { new VkPushConstantRangePublic(VkShaderStageFlagsPublic.Vertex, 0, 64) });
        _pipeline = new VulkanSpritePipeline(
            device, _target.RenderPass, _vertexShader, _fragmentShader, _descriptorSetLayout, _pipelineLayout);
    }

    public VulkanDevice Device => _target.Device;
    public VulkanSpritePipeline Pipeline => _pipeline;

    /// <summary>Null unless the target was built with validation.</summary>
    public ValidationLog? Log => _target.Log;

    public SpriteRenderer CreateRenderer(int maxSpritesPerFrame)
        => new(Device, _target.Allocator, _pipeline, swapchainImageCount: 1, maxSpritesPerFrame);

    /// <summary>A texture of one opaque texel; the target owns it.</summary>
    public SpriteTexture CreateTexture(byte r, byte g, byte b)
    {
        VulkanImage image = VulkanImage.CreateFromPngImage(
            Device, _target.Allocator, _target.Uploader, new PngImage(1, 1, new byte[] { r, g, b, 255 }));
        var texture = new SpriteTexture(image, new VulkanSampler(Device));
        _textures.Add(texture);
        return texture;
    }

    /// <summary>
    /// Draws one batch over a black background and returns the pixels, row by row, as opaque
    /// 0xAABBGGRR. Sprite positions are clip-space coordinates.
    /// </summary>
    public uint[] Draw(SpriteRenderer renderer, IReadOnlyList<global::DualFrontier.Runtime.Sprite.Sprite> sprites)
        => _target.Draw(commands =>
        {
            renderer.BeginFrame(0);
            foreach (global::DualFrontier.Runtime.Sprite.Sprite sprite in sprites)
            {
                renderer.Submit(sprite);
            }
            renderer.EndFrame(commands, Matrix4x4.Identity);
        });

    /// <summary>The pixel under a clip-space position.</summary>
    public static uint PixelAt(uint[] pixels, Vector2 clipPosition)
    {
        int x = (int)((clipPosition.X + 1f) * 0.5f * Size);
        int y = (int)((clipPosition.Y + 1f) * 0.5f * Size);
        return pixels[y * Size + x];
    }

    public void Dispose()
    {
        Device.WaitIdle();
        foreach (SpriteTexture texture in _textures)
        {
            texture.Dispose();
        }
        _pipeline.Dispose();
        _pipelineLayout.Dispose();
        _descriptorSetLayout.Dispose();
        _fragmentShader.Dispose();
        _vertexShader.Dispose();
        _target.Dispose();
    }
}
