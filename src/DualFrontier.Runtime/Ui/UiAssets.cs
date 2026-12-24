using DualFrontier.Runtime.Graphics;

namespace DualFrontier.Runtime.Ui;

/// <summary>The files the views are drawn with, as they are read: what the graphics card gets is made from them.</summary>
internal sealed class UiAssets
{
    private UiAssets(UiAtlas atlas, byte[] vertexShader, byte[] fragmentShader)
    {
        Atlas = atlas;
        VertexShader = vertexShader;
        FragmentShader = fragmentShader;
    }

    public UiAtlas Atlas { get; }
    public byte[] VertexShader { get; }
    public byte[] FragmentShader { get; }

    /// <summary>Touches nothing but the files, so any thread may call it.</summary>
    /// <exception cref="Core.Interop.CannotStartException">A file is missing or damaged.</exception>
    public static UiAssets Load(string assetRoot) => new(
        UiAtlas.Load(Path.Combine(assetRoot, "fonts", "ui.dfatlas")),
        VulkanShaderModule.ReadShader(Path.Combine(assetRoot, "shaders", "ui.vert.spv")),
        VulkanShaderModule.ReadShader(Path.Combine(assetRoot, "shaders", "ui.frag.spv")));
}
