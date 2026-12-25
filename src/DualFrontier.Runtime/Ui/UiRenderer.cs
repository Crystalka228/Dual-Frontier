using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Sprite;

namespace DualFrontier.Runtime.Ui;

/// <summary>
/// Draws an <see cref="IUiView"/> in the render pass of the sprites. What the graphics card needs for that is
/// made with the first view and kept until the runtime is disposed, so that a view opened again takes no new
/// memory: the allocator gives none back.
/// </summary>
public sealed class UiRenderer : IDisposable
{
    // More glyphs than a window full of the smallest text a person reads.
    internal const int Capacity = 8192;

    private readonly VulkanDevice _device;
    private readonly MemoryAllocator _allocator;
    private readonly TextureUploader _uploader;
    private readonly VulkanRenderPass _renderPass;
    private readonly SpriteDescriptorSetLayout _descriptorSetLayout;
    private readonly bool _targetEncodes;
    private readonly string _assetRoot;

    private Task<UiAssets>? _loading;
    private UiAssets? _assets;
    private UiDeviceState? _deviceState;
    private UiDrawList? _list;
    private IUiView? _drawnView;
    private ulong _drawnRevision;
    private uint _drawnWidth;
    private uint _drawnHeight;
    private bool _disposed;

    /// <param name="device">Draws.</param>
    /// <param name="allocator">Gives the memory of the atlas and the instances.</param>
    /// <param name="uploader">Brings the atlas to the card.</param>
    /// <param name="renderPass">The pass the views are recorded in, or one compatible with it.</param>
    /// <param name="targetFormat">What that pass draws to.</param>
    /// <param name="descriptorSetLayout">One sampled image for the fragment shader.</param>
    /// <param name="assetRoot">Holds <c>fonts/</c> and <c>shaders/</c>.</param>
    internal UiRenderer(
        VulkanDevice device,
        MemoryAllocator allocator,
        TextureUploader uploader,
        VulkanRenderPass renderPass,
        VkFormatPublic targetFormat,
        SpriteDescriptorSetLayout descriptorSetLayout,
        string assetRoot)
    {
        _device = device;
        _allocator = allocator;
        _uploader = uploader;
        _renderPass = renderPass;
        _targetEncodes = EncodesSrgb(targetFormat);
        _descriptorSetLayout = descriptorSetLayout;
        _assetRoot = assetRoot;
    }

    /// <summary>True once the graphics card holds something for the views.</summary>
    internal bool IsMade => _deviceState is not null;

    /// <summary>
    /// Begins to read the files on another thread, so that the first view need not wait for them. Without this
    /// call it reads them itself.
    /// </summary>
    public void BeginLoading()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_loading is null && _assets is null && _list is null)
        {
            string assetRoot = _assetRoot;
            _loading = Task.Run(() => UiAssets.Load(assetRoot));
        }
    }

    /// <summary>Waits until the files are read, and reads them when nobody has begun to.</summary>
    /// <exception cref="Core.Interop.CannotStartException">A file is missing or damaged.</exception>
    public void FinishLoading()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_list is null)
        {
            _assets ??= _loading is null ? UiAssets.Load(_assetRoot) : _loading.GetAwaiter().GetResult();
            _loading = null;
        }
    }

    /// <summary>
    /// Records the view for a target of the given size, with the viewport and the scissor set to all of it. The
    /// caller waits for the fence of the last frame before it records the next, because an unchanged drawing
    /// and a changed one lie in the same memory.
    /// </summary>
    public void Record(VulkanCommandBuffer commandBuffer, IUiView view, uint width, uint height)
    {
        ArgumentNullException.ThrowIfNull(commandBuffer);
        ArgumentNullException.ThrowIfNull(view);
        ObjectDisposedException.ThrowIf(_disposed, this);

        UiDeviceState deviceState = _deviceState ?? Make();
        UiDrawList list = _list!;
        ulong revision = view.Revision;
        if (view != _drawnView || revision != _drawnRevision || width != _drawnWidth || height != _drawnHeight)
        {
            // Forgotten first: a view that throws leaves half a drawing in the list.
            _drawnView = null;
            list.Begin(UiViewport.Fit(width, height));
            view.Draw(list);
            list.End();
            deviceState.Write(list.Instances);
            _drawnView = view;
            _drawnRevision = revision;
            _drawnWidth = width;
            _drawnHeight = height;
        }
        deviceState.Record(commandBuffer, list.Runs, width, height);
    }

    /// <summary>
    /// Lets go of the view drawn last, which may hold much more than a picture. What was made on the card stays, and
    /// the next view is drawn anew.
    /// </summary>
    internal void Forget() => _drawnView = null;

    /// <summary>Releases everything. The device must be idle.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _deviceState?.Dispose();
        _deviceState = null;
        _drawnView = null;
        _disposed = true;
    }

    /// <summary>
    /// Whether the hardware turns the linear light a shader writes into sRGB. A target that does not gets sRGB
    /// from the shader; what is translucent then blends in sRGB, as in a browser, and comes out a little darker.
    /// </summary>
    internal static bool EncodesSrgb(VkFormatPublic format)
        => format is VkFormatPublic.R8G8B8A8_SRgb or VkFormatPublic.B8G8R8A8_SRgb or VkFormatPublic.A8B8G8R8_SRgb_Pack32;

    private UiDeviceState Make()
    {
        FinishLoading();
        UiAssets assets = _assets!;
        _deviceState = new UiDeviceState(
            _device, _allocator, _uploader, _renderPass, _descriptorSetLayout, assets, _targetEncodes, Capacity);
        _list = new UiDrawList(assets.Atlas.Fonts, Capacity);
        // The texels are on the card now, and the list has the fonts.
        _assets = null;
        return _deviceState;
    }
}
