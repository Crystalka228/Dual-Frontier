using System.Numerics;
using System.Runtime.InteropServices;
using AwesomeAssertions;
using DualFrontier.Application.Bridge;
using DualFrontier.Application.Bridge.Commands;
using DualFrontier.Contracts.Core;
using DualFrontier.Launcher;
using DualFrontier.Runtime.Diagnostic;
using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Native.Xcb;
using DualFrontier.Runtime.Sprite;
using DualFrontier.Runtime.Ui;
using DualFrontier.Runtime.Window;
using Xunit;

namespace DualFrontier.Runtime.Tests;

/// <summary>Pictures taken from the frames of the real <see cref="LauncherRenderer"/> on a real window.</summary>
public sealed class LauncherCaptureTests
{
    // The clear colour (0.05, 0.10, 0.20) as an sRGB swapchain stores it. Its channels differ, so a
    // picture with red and blue exchanged does not pass for it.
    private const uint Background = 0xFF7C593F;

    [RequiresDisplayFact]
    public void Without_the_switch_there_is_no_capture_and_frames_are_drawn()
    {
        using var scene = new Scene(capture: false);

        scene.Renderer.RenderFrame(0);

        scene.Runtime.FrameCapture.Should().BeNull();
    }

    [RequiresDisplayFact]
    public void A_picture_is_ready_when_the_frame_that_took_the_request_returns()
    {
        using var scene = new Scene(capture: true);
        FrameCapture capture = scene.Runtime.FrameCapture!;
        scene.ShowPawnAtCentre();
        scene.Runtime.Camera.Zoom = 10f;

        scene.Renderer.RenderFrame(0);
        capture.TryTake(out _).Should().BeFalse("nobody asked for the first frame");
        capture.Buffer.Should().BeNull("memory is taken with the first picture");

        CapturedFrame picture = scene.Take();

        picture.Width.Should().Be((int)scene.Runtime.Swapchain.Width);
        picture.Height.Should().Be((int)scene.Runtime.Swapchain.Height);
        picture.PixelsRgba8.Should().HaveCount(picture.Width * picture.Height * 4);
        picture.FrameNumber.Should().BeGreaterThan(1);
        PixelAt(picture, 0, 0).Should().Be(Background);
        PixelAt(picture, picture.Width / 2, picture.Height / 2).Should().NotBe(Background, "the pawn covers the centre");
        capture.IsRequested.Should().BeFalse();
        capture.TryTake(out _).Should().BeFalse("a picture is handed over once");
    }

    [RequiresDisplayFact]
    public void Every_picture_uses_the_same_memory()
    {
        using var scene = new Scene(capture: true);
        FrameCapture capture = scene.Runtime.FrameCapture!;
        CapturedFrame first = scene.Take();
        VulkanBuffer held = capture.Buffer!;

        CapturedFrame last = scene.Take();

        capture.Buffer.Should().BeSameAs(held);
        held.Size.Should().Be((ulong)first.PixelsRgba8.Length);
        last.PixelsRgba8.Should().NotBeSameAs(first.PixelsRgba8, "a picture is the caller's to keep");
        last.FrameNumber.Should().BeGreaterThan(first.FrameNumber);
    }

    [RequiresXcbFact]
    public void A_request_outlives_the_frames_lost_to_a_resize()
    {
        using var scene = new Scene(capture: true);
        FrameCapture capture = scene.Runtime.FrameCapture!;
        scene.Take().Width.Should().Be(Scene.Width);

        scene.Resize(Scene.Width + 100, Scene.Height + 60);
        int lostFrames = 0;
        CapturedFrame? picture = null;
        for (int i = 0; i < 200 && (lostFrames == 0 || picture is null); i++)
        {
            // Until the driver has noticed the new size, frames of the old one go on arriving.
            capture.Request();
            IntPtr swapchain = scene.Runtime.Swapchain.Handle;
            scene.Renderer.RenderFrame(0);
            bool lost = scene.Runtime.Swapchain.Handle != swapchain;
            bool taken = capture.TryTake(out picture);

            lostFrames += lost ? 1 : 0;
            taken.Should().Be(!lost, "a frame that met the stale swapchain gives no picture, any other does");
            capture.IsRequested.Should().Be(lost);
        }

        lostFrames.Should().BeGreaterThan(0, "otherwise the resize was never met");
        picture.Should().NotBeNull();
        picture!.Width.Should().Be(Scene.Width + 100);
        picture.Height.Should().Be(Scene.Height + 60);
        picture.PixelsRgba8.Should().HaveCount(picture.Width * picture.Height * 4);
        capture.Buffer!.Size.Should().Be((ulong)picture.PixelsRgba8.Length, "the buffer follows the swapchain");
        PixelAt(picture, picture.Width - 1, picture.Height - 1).Should().Be(Background);
    }

    /// <summary>
    /// The window grows after the request, which whoever asked cannot foresee. A copy of it would need
    /// more memory than the capture can take, and taking it throws out of the frame loop.
    /// </summary>
    [RequiresXcbFact]
    public void A_window_too_large_for_a_picture_is_drawn_and_the_request_waits()
    {
        const int hugeWidth = 5000;
        const int hugeHeight = 3600;
        using var scene = new Scene(capture: true);
        FrameCapture capture = scene.Runtime.FrameCapture!;
        scene.DrawUntilTheWindowIs(Scene.Width, Scene.Height);

        // Every frame is asked for, so the one that is lost at present leaves a copy that nobody has
        // collected. No later frame may collect it.
        scene.Resize(hugeWidth, hugeHeight);
        scene.DrawUntilTheWindowIs(hugeWidth, hugeHeight, beforeEachFrame: capture.Request);
        scene.Renderer.RenderFrame(0);
        scene.Renderer.RenderFrame(0);

        capture.TryTake(out _).Should().BeFalse();
        capture.IsRequested.Should().BeTrue();

        scene.Resize(Scene.Width, Scene.Height);
        scene.DrawUntilTheWindowIs(Scene.Width, Scene.Height);
        CapturedFrame picture = scene.Take();
        picture.Width.Should().Be(Scene.Width);
        picture.Height.Should().Be(Scene.Height);
    }

    [RequiresDisplayFact]
    public void A_new_request_forgets_the_picture_nobody_took()
    {
        using var scene = new Scene(capture: true);
        FrameCapture capture = scene.Runtime.FrameCapture!;
        capture.Request();
        for (int i = 0; i < 200 && capture.IsRequested; i++)
        {
            scene.Renderer.RenderFrame(0);
        }
        capture.IsRequested.Should().BeFalse();

        capture.Request();

        capture.TryTake(out _).Should().BeFalse("that picture is older than the request");
    }

    [RequiresDisplayFact]
    public void A_screen_lies_over_the_game_while_it_is_open_and_leaves_no_trace()
    {
        using var scene = new Scene(capture: true);
        scene.ShowPawnAtCentre();
        scene.Runtime.Camera.Zoom = 10f;
        byte[] game = scene.Take().PixelsRgba8;
        scene.Runtime.Ui.IsMade.Should().BeFalse("a game that opens no screen takes nothing for one");
        ulong closed = scene.Runtime.MemoryAllocator.UsedBytes;

        scene.Renderer.Screen = new CornerView();
        CapturedFrame open = scene.Take();
        ulong opened = scene.Runtime.MemoryAllocator.UsedBytes;

        PixelAt(open, 0, 0).Should().Be(CornerView.Pixel);
        PixelAt(open, open.Width / 2, open.Height / 2).Should().NotBe(Background, "the pawn is still there");
        opened.Should().BeGreaterThan(closed);

        scene.Renderer.Screen = null;
        scene.Take().PixelsRgba8.Should().Equal(game);
        scene.Renderer.Screen = new CornerView();
        scene.Take().PixelsRgba8.Should().Equal(open.PixelsRgba8);
        scene.Runtime.MemoryAllocator.UsedBytes.Should().Be(opened, "a screen opened again takes no new memory");
    }

    [RequiresXcbFact]
    public void An_open_screen_follows_the_size_of_the_window()
    {
        using var scene = new Scene(capture: true);
        scene.Renderer.Screen = new CornerView();
        scene.Take();

        foreach ((int width, int height) in new[] { (1024, 768), (900, 300), (Scene.Width, Scene.Height) })
        {
            scene.Resize(width, height);
            scene.DrawUntilTheWindowIs(width, height);
            CapturedFrame picture = scene.Take();

            PixelAt(picture, 0, 0).Should().Be(CornerView.Pixel);
            PixelAt(picture, width - 1, height - 1).Should().Be(CornerView.Pixel);
            PixelAt(picture, width / 2, height / 2).Should().Be(Background);
        }
    }

    [RequiresVulkanValidationFact]
    public void The_validation_layer_has_nothing_to_say_about_a_screen_a_resize_and_the_end_of_the_runtime()
    {
        ValidationLog log;
        using (var scene = new Scene(capture: true, validate: true))
        {
            log = scene.Runtime.ValidationLayer!.Log;
            scene.ShowPawnAtCentre();
            scene.Take();

            scene.Renderer.Screen = new CornerView();
            scene.Take();
            scene.Renderer.RenderFrame(0);
            scene.Resize(1024, 768);
            scene.DrawUntilTheWindowIs(1024, 768);
            scene.Take();
            scene.Renderer.Screen = null;
            scene.Take();
        }

        // The layer names what is still alive when the device goes, so this holds that the screen's part is released.
        log.Snapshot().Should().BeEmpty();
    }

    [RequiresVulkanValidationFact]
    public void The_validation_layer_has_nothing_to_say_about_a_capture()
    {
        using var scene = new Scene(capture: true, validate: true);

        for (int i = 0; i < 5; i++)
        {
            scene.Take();
            scene.Renderer.RenderFrame(0);
        }

        scene.Runtime.ValidationLayer!.Log.Snapshot().Should().BeEmpty();
    }

    [RequiresDisplayFact]
    public void Collecting_a_frame_that_was_not_submitted_is_refused()
    {
        using var scene = new Scene(capture: true);
        FrameCapture capture = scene.Runtime.FrameCapture!;
        using VulkanCommandBuffer commands = scene.Runtime.GraphicsCommandPool.AllocateBuffer();
        capture.Request();
        commands.Begin();
        capture.Record(commands, imageIndex: 0);
        commands.End();

        Action act = capture.Collect;

        act.Should().Throw<InvalidOperationException>().WithMessage("*not submitted*");
        capture.IsRequested.Should().BeTrue();
    }

    private static uint PixelAt(CapturedFrame picture, int x, int y)
        => MemoryMarshal.Cast<byte, uint>(picture.PixelsRgba8)[y * picture.Width + x];

    /// <summary>A mark in the first and in the last corner of the window, and a word.</summary>
    private sealed class CornerView : IUiView
    {
        public const uint Pixel = 0xFFFFC845;

        public ulong Revision => 1;

        public void Draw(IUiCanvas canvas)
        {
            UiRect window = canvas.Window;
            canvas.Fill(new UiRect(window.Left, window.Top, 40f, 40f), UiColour.Rgb(0x45C8FF));
            canvas.Fill(new UiRect(window.Right - 40f, window.Bottom - 40f, 40f, 40f), UiColour.Rgb(0x45C8FF));
            canvas.Text("Weather", 100f, 40f, new UiTextStyle(UiFont.Text, 20f), UiColour.Rgb(0xFFFFFF));
        }
    }

    private sealed class Scene : IDisposable
    {
        public const int Width = 640;
        public const int Height = 480;

        private const int MapTiles = 200;
        private const float CentreTile = MapTiles / 2f;

        private readonly PresentationBridge _bridge = new();
        private readonly SpriteTexture _atlas;

        public Runtime Runtime { get; }
        public LauncherRenderer Renderer { get; }

        public Scene(bool capture, bool validate = false)
        {
            Runtime = Runtime.Create(new RuntimeOptions
            {
                Window = new WindowOptions { Title = "Capture", Width = Width, Height = Height },
                EnableValidationLayer = validate,
                EnableFrameCapture = capture,
            });
            VulkanImage image = VulkanImage.CreateFromPngImage(
                Runtime.VulkanDevice, Runtime.MemoryAllocator, Runtime.TextureUploader,
                LauncherProceduralAtlas.GenerateAtlas());
            _atlas = new SpriteTexture(image, new VulkanSampler(Runtime.VulkanDevice));
            var state = new SceneState();
            Renderer = new LauncherRenderer(
                Runtime, _bridge, new RenderCommandDispatcher(state), state, _atlas,
                new MapView(MapTiles, MapTiles));
            Renderer.Initialize();
        }

        public void ShowPawnAtCentre()
            => _bridge.Enqueue(new EntityAppearedCommand(new EntityId(1, 1), CentreTile, CentreTile));

        /// <summary>Asks for a picture and draws until it is there: a new window may lose a frame or two.</summary>
        public CapturedFrame Take()
        {
            Runtime.FrameCapture!.Request();
            for (int i = 0; i < 200; i++)
            {
                Renderer.RenderFrame(0);
                if (Runtime.FrameCapture.TryTake(out CapturedFrame? picture))
                {
                    return picture;
                }
            }
            throw new InvalidOperationException("No frame reached the display.");
        }

        /// <summary>The driver may notice a new size only after some frames.</summary>
        public void DrawUntilTheWindowIs(int width, int height, Action? beforeEachFrame = null)
        {
            for (int i = 0; i < 200 && !IsDrawnAs(width, height); i++)
            {
                beforeEachFrame?.Invoke();
                Renderer.RenderFrame(0);
            }
            IsDrawnAs(width, height).Should().BeTrue();
        }

        private bool IsDrawnAs(int width, int height)
            => Runtime.Swapchain.Width == width && Runtime.Swapchain.Height == height;

        // The window is not mapped, so no window manager can overrule the size.
        public void Resize(int width, int height)
        {
            var window = (XcbWindow)Runtime.Window;
            uint[] values = { (uint)width, (uint)height };
            XcbApi.xcb_configure_window(
                window.Connection, window.WindowId,
                (ushort)(XcbConstants.XCB_CONFIG_WINDOW_WIDTH | XcbConstants.XCB_CONFIG_WINDOW_HEIGHT),
                ref values[0]);
            XcbApi.xcb_flush(window.Connection);
            SpinWait.SpinUntil(
                () =>
                {
                    window.PumpMessages();
                    return window.Width == width && window.Height == height;
                },
                TimeSpan.FromSeconds(5)).Should().BeTrue();
        }

        public void Dispose()
        {
            Renderer.Dispose();
            _atlas.Dispose();
            Runtime.Dispose();
        }
    }
}
