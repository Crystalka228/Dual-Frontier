using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using DualFrontier.Runtime.Backdrop;
using DualFrontier.Runtime.Diagnostic;
using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Native.Xcb;
using DualFrontier.Runtime.Sprite;
using DualFrontier.Runtime.Tests.Ui;
using DualFrontier.Runtime.Ui;
using DualFrontier.Runtime.Window;
using Xunit;

namespace DualFrontier.Runtime.Tests.Backdrop;

/// <summary>The background of the main menu, drawn off the screen on whatever device the host has.</summary>
public sealed class PlanetBackdropTests
{
    private const uint Width = 320;
    private const uint Height = 180;

    // Both turns are whole after this many seconds.
    private const double SecondsUntilAllRepeats = 186_000.0;

    [RequiresVulkanFact]
    public void One_time_and_one_seed_are_one_picture_whatever_was_drawn_before()
    {
        using var scene = new Scene();

        uint[] first = scene.Draw(seed: 1, time: 100.02);
        uint[] other = scene.Draw(seed: 1, time: 160.0);
        uint[] again = scene.Draw(seed: 1, time: 100.02);

        again.Should().Equal(first);
        other.Should().NotEqual(first);
        scene.Draw(seed: 2, time: 100.02).Should().NotEqual(first);
    }

    [RequiresVulkanFact]
    public void After_a_hundred_days_it_turns_as_on_the_first()
    {
        using var scene = new Scene();

        // A float has no parts of a second left at the later time, so the fraction is what tells the two apart.
        uint[] first = scene.Draw(seed: 1, time: 100.37);

        scene.Draw(seed: 1, time: 100.37 + 48 * SecondsUntilAllRepeats).Should().Equal(first);
    }

    [RequiresVulkanFact]
    public void The_planet_is_drawn_anew_only_when_a_step_has_passed()
    {
        using var scene = new Scene();

        for (int frame = 0; frame < 60; frame++)
        {
            scene.Draw(seed: 1, time: 10.0 + (frame + 0.5) / 60.0);
        }

        scene.Planet.Drawings.Should().Be(20);
    }

    [RequiresVulkanFact]
    public void While_the_time_stands_the_planet_is_drawn_once_and_every_frame_shows_it()
    {
        using var scene = new Scene();

        uint[] first = scene.Draw(seed: 3, time: 300.0);

        scene.Draw(seed: 3, time: 300.0).Should().Equal(first);
        scene.Planet.Drawings.Should().Be(1);
    }

    [RequiresVulkanFact]
    public void The_side_of_the_texts_is_dark()
    {
        using var scene = new Scene();

        uint[] pixels = scene.Draw(seed: 1, time: 0.0);

        double light = 0;
        for (int i = 0; i < pixels.Length; i++)
        {
            light += i % Width < Width / 3 ? (pixels[i] >> 8) & 0xFF : 0;
        }
        (light / (Width / 3 * Height)).Should().BeLessThan(8.0);
    }

    [RequiresVulkanFact]
    public void A_frame_with_the_planet_allocates_nothing()
    {
        using var scene = new Scene();
        long allocated = -1;

        scene.Target.Draw(
            commands => allocated += AllocatedBytes.LeastOf(() => scene.Planet.Record(commands, Width, Height)),
            before: commands => allocated = AllocatedBytes.LeastOf(() =>
            {
                scene.Planet.Time += 1.0;
                scene.Planet.Prepare(commands, Width, Height);
            }));

        allocated.Should().Be(0);
    }

    /// <summary>The picture holds nothing until it is drawn, and reading it then is undefined.</summary>
    [RequiresVulkanFact]
    public void A_planet_that_was_never_prepared_is_not_shown()
    {
        using var scene = new Scene();

        scene.Target.Draw(commands => scene.Planet.Invoking(p => p.Record(commands, Width, Height))
            .Should().Throw<InvalidOperationException>().WithMessage("*before it was prepared*"));
    }

    /// <summary>The two shaders take one block of numbers from one struct, and light one planet with one star.</summary>
    [Fact]
    public void Both_shaders_have_the_same_constants()
    {
        string planet = Source("planet.frag");
        string sky = Source("sky.frag");

        string block = Part(planet, @"layout\(push_constant\).*?\};");
        Part(sky, @"layout\(push_constant\).*?\};").Should().Be(block);
        Part(sky, @"const vec3 Sun = .*?;").Should().Be(Part(planet, @"const vec3 Sun = .*?;"));

        // Without padding in between, as every vec2 lies at a multiple of eight.
        uint size = 0;
        foreach (Match member in Regex.Matches(block, @"^\s+(vec2|float|uint) \w+;", RegexOptions.Multiline))
        {
            uint alignment = member.Groups[1].Value == "vec2" ? 8u : 4u;
            (size % alignment).Should().Be(0, member.Value);
            size += alignment;
        }
        size.Should().Be(PlanetConstants.Size);
        Marshal.SizeOf<PlanetConstants>().Should().Be((int)PlanetConstants.Size);

        static string Source(string name)
            => File.ReadAllText(Path.Combine(Repository.Root, "tools", "shaders", name)).Replace("\r", "");

        static string Part(string source, string pattern)
        {
            Match match = Regex.Match(source, pattern, RegexOptions.Singleline);
            match.Success.Should().BeTrue(pattern);
            return match.Value;
        }
    }

    [RequiresDisplayFact]
    public void In_a_frame_it_lies_behind_the_view_and_a_frame_without_it_is_as_before()
    {
        using var window = new WindowScene();
        var view = new MarkView();
        byte[] before = window.Take(view: null, planet: null);

        using PlanetBackdrop planet = window.Runtime.CreatePlanetBackdrop();
        planet.Seed = 3;
        planet.Time = 300.0;
        byte[] shown = window.Take(view: null, planet);
        byte[] under = window.Take(view, planet);
        byte[] after = window.Take(view: null, planet: null);

        after.Should().Equal(before);
        PixelsLike(shown, before).Should().Be(0, "it covers the whole window");
        under.AsSpan(0, 4).ToArray().Should().Equal(MarkView.Pixel);
        under.AsSpan(under.Length / 2).SequenceEqual(shown.AsSpan(shown.Length / 2))
            .Should().BeTrue("below the mark there is the planet alone");

        window.Runtime.VulkanDevice.WaitIdle();
    }

    [RequiresVulkanValidationFact]
    public void The_validation_layer_has_nothing_to_say_about_it()
    {
        ValidationLog log;
        using (var scene = new Scene(validation: true))
        {
            log = scene.Target.Log!;
            scene.Draw(seed: 1, time: 0.0);
            scene.Draw(seed: 1, time: 0.0);
            scene.Draw(seed: 1, time: 1.0);
        }

        log.Snapshot().Should().BeEmpty();
    }

    [RequiresVulkanValidationFact]
    public void The_validation_layer_has_nothing_to_say_about_it_in_a_window_that_changes_its_size()
    {
        ValidationLog log;
        using (var window = new WindowScene(validation: true))
        {
            log = window.Runtime.ValidationLayer!.Log;
            using PlanetBackdrop planet = window.Runtime.CreatePlanetBackdrop();
            window.Take(new MarkView(), planet);
            window.Resize(500, 200);
            window.Take(new MarkView(), planet).Should().HaveCount(500 * 200 * 4);
            planet.Drawings.Should().Be(2, "another part of the planet is in the window");
            planet.Time = 1.0;
            window.Take(view: null, planet);
            window.Take(view: null, planet: null);
            window.Runtime.VulkanDevice.WaitIdle();
        }

        log.Snapshot().Should().BeEmpty();
    }

    private static int PixelsLike(byte[] picture, byte[] other)
    {
        ReadOnlySpan<uint> one = MemoryMarshal.Cast<byte, uint>(picture), two = MemoryMarshal.Cast<byte, uint>(other);
        int like = 0;
        for (int i = 0; i < one.Length; i++)
        {
            like += one[i] == two[i] ? 1 : 0;
        }
        return like;
    }

    private sealed class MarkView : IUiView
    {
        public static readonly byte[] Pixel = [0x45, 0xC8, 0xFF, 0xFF];

        public ulong Revision => 1;

        public void Draw(IUiCanvas canvas)
            => canvas.Fill(new UiRect(canvas.Window.Left, canvas.Window.Top, 40f, 40f), UiColour.Rgb(0x45C8FF));
    }

    /// <summary>The frames of a runtime with a window, one after another, each with its picture.</summary>
    private sealed class WindowScene : IDisposable
    {
        // No colour of the planet comes near it.
        private static readonly Vector4 Clear = new(1f, 0f, 1f, 1f);

        public WindowScene(bool validation = false)
            => Runtime = Runtime.Create(new RuntimeOptions
            {
                Window = new WindowOptions { Title = "Planet", Width = (int)Width, Height = (int)Height },
                EnableValidationLayer = validation,
                EnableFrameCapture = true,
            });

        public Runtime Runtime { get; }

        // The window is not mapped, so no window manager can overrule the size.
        public void Resize(int width, int height)
        {
            var window = (XcbWindow)Runtime.Window;
            uint[] values = [(uint)width, (uint)height];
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

            Runtime.VulkanDevice.WaitIdle();
            Runtime.Swapchain.Recreate((uint)width, (uint)height);
            Runtime.RecreateFramebuffersForSwapchain();
        }

        public byte[] Take(IUiView? view, PlanetBackdrop? planet)
        {
            using VulkanCommandBuffer commands = Runtime.GraphicsCommandPool.AllocateBuffer();
            using var acquired = new VulkanSemaphore(Runtime.VulkanDevice);
            using var rendered = new VulkanSemaphore(Runtime.VulkanDevice);
            using var fence = new VulkanFence(Runtime.VulkanDevice);
            uint image = Runtime.Swapchain.AcquireNextImage(acquired.Handle, IntPtr.Zero, out bool outOfDate);
            outOfDate.Should().BeFalse();
            Runtime.FrameCapture!.Request();
            commands.Begin();
            Runtime.RecordSpritesFrame(commands, (int)image, [], Matrix4x4.Identity, Clear, view, planet);
            Runtime.FrameCapture.Record(commands, (int)image);
            commands.End();
            commands.SubmitTo(
                Runtime.VulkanDevice.GraphicsQueue, acquired.Handle, signalSemaphore: rendered.Handle, fence: fence);
            Runtime.Swapchain.Present(Runtime.VulkanDevice.GraphicsQueue, rendered.Handle, image);
            fence.Wait();
            Runtime.VulkanDevice.WaitIdle();
            Runtime.FrameCapture.Collect();
            Runtime.FrameCapture.TryTake(out CapturedFrame? picture).Should().BeTrue();
            return picture!.PixelsRgba8;
        }

        public void Dispose() => Runtime.Dispose();
    }

    private sealed class Scene : IDisposable
    {
        private readonly SpriteDescriptorSetLayout _layout;

        public Scene(bool validation = false)
        {
            const VkFormatPublic format = VkFormatPublic.B8G8R8A8_SRgb;
            Target = new OffscreenTarget(Width, Height, format, validation);
            _layout = new SpriteDescriptorSetLayout(Target.Device);
            Planet = new PlanetBackdrop(
                Target.Device, Target.Allocator, Target.RenderPass, format, _layout, Path.Combine(Repository.Root, "assets"));
        }

        public OffscreenTarget Target { get; }
        public PlanetBackdrop Planet { get; }

        public uint[] Draw(uint seed, double time)
        {
            Planet.Seed = seed;
            Planet.Time = time;
            return Target.Draw(c => Planet.Record(c, Width, Height), before: c => Planet.Prepare(c, Width, Height));
        }

        public void Dispose()
        {
            Target.Device.WaitIdle();
            Planet.Dispose();
            _layout.Dispose();
            Target.Dispose();
        }
    }
}
