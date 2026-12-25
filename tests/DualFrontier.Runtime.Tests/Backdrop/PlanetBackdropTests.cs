using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using DualFrontier.Runtime.Backdrop;
using DualFrontier.Runtime.Diagnostic;
using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Native.Vulkan;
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

    // The ground has turned once after this many seconds, and the clouds have not.
    private const double SecondsForOneTurnOfTheGround = 1500.0;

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
    public void The_clouds_move_over_the_ground()
    {
        PlanetConstants before = PlanetConstants.For(Width, Height, seed: 1, seconds: 0.0, targetEncodes: true);
        PlanetConstants after = PlanetConstants.For(
            Width, Height, seed: 1, SecondsForOneTurnOfTheGround, targetEncodes: true);
        (after.GroundCos, after.GroundSin).Should().Be((before.GroundCos, before.GroundSin));
        using var scene = new Scene();

        uint[] first = scene.Draw(seed: 1, time: 0.0);

        scene.Draw(seed: 1, SecondsForOneTurnOfTheGround).Should().NotEqual(first);
    }

    /// <summary>
    /// Only the part of the picture that the window shows is drawn. A window that is higher shows the planet down to
    /// its lower rim and a wider one to its right rim, at the same scale, so their pictures have more than is needed.
    /// </summary>
    [RequiresVulkanTheory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public void Nothing_of_the_planet_is_missing_at_the_edge_of_the_window(uint wider, uint higher)
    {
        using var scene = new Scene();
        uint[] shown = scene.Draw(seed: 3, time: 300.0);

        uint[] fromMore = scene.Draw(seed: 3, time: 300.0, pictureFor: (wider * Width, higher * Height));

        scene.Planet.Drawings.Should().Be(2);
        shown.Should().Equal(fromMore);
    }

    /// <summary>
    /// The sky reads the planet out of its small picture, so both have to agree on its size there. The planet drawn
    /// right at the pixels of the window tells the size: the shown one has its edges where that one has them, and not
    /// where a planet a little smaller or larger has them.
    /// </summary>
    [RequiresVulkanFact]
    public void The_planet_has_the_same_size_in_its_picture_and_in_the_sky()
    {
        using var scene = new Scene(width: 960, height: 540);
        uint[] shown = scene.Draw(seed: 3, time: 300.0);

        double same = scene.EdgesApart(shown, scene.DrawPlanetAlone(seed: 3, time: 300.0, scale: 1.0f));

        same.Should().BeLessThan(scene.EdgesApart(shown, scene.DrawPlanetAlone(seed: 3, time: 300.0, scale: 0.98f)));
        same.Should().BeLessThan(scene.EdgesApart(shown, scene.DrawPlanetAlone(seed: 3, time: 300.0, scale: 1.02f)));
    }

    /// <summary>One target turns linear light into sRGB by itself and for the other the shader does it.</summary>
    [RequiresVulkanFact]
    public void A_target_that_does_not_encode_shows_the_same_picture()
    {
        using var encodes = new Scene();
        using var plain = new Scene(format: VkFormatPublic.B8G8R8A8_UNorm);

        uint[] one = encodes.Draw(seed: 3, time: 300.0), other = plain.Draw(seed: 3, time: 300.0);

        int most = 0;
        for (int i = 0; i < one.Length; i++)
        {
            for (int shift = 0; shift < 24; shift += 8)
            {
                most = Math.Max(most, Math.Abs((int)((one[i] >> shift) & 0xFF) - (int)((other[i] >> shift) & 0xFF)));
            }
        }
        most.Should().BeLessThanOrEqualTo(2, "the two only round differently");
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

    /// <summary>The game draws its frames with a camera, and that is a way in of its own.</summary>
    [RequiresDisplayFact]
    public void A_frame_seen_by_a_camera_has_it_too()
    {
        using var window = new WindowScene();
        using PlanetBackdrop planet = window.Runtime.CreatePlanetBackdrop();
        planet.Seed = 3;
        planet.Time = 300.0;
        byte[] shown = window.Take(view: null, planet);
        byte[] without = window.Take(view: null, planet: null);

        byte[] seen = window.Take(view: null, planet, new Camera2D { Position = new Vector2(40f, 30f), Zoom = 2f });

        seen.Should().Equal(shown, "no camera moves it");
        seen.Should().NotEqual(without);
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

        /// <summary>Draws a frame and returns its picture. Without a camera the frame takes a matrix.</summary>
        public byte[] Take(IUiView? view, PlanetBackdrop? planet, Camera2D? camera = null)
        {
            using VulkanCommandBuffer commands = Runtime.GraphicsCommandPool.AllocateBuffer();
            using var acquired = new VulkanSemaphore(Runtime.VulkanDevice);
            using var rendered = new VulkanSemaphore(Runtime.VulkanDevice);
            using var fence = new VulkanFence(Runtime.VulkanDevice);
            uint image = Runtime.Swapchain.AcquireNextImage(acquired.Handle, IntPtr.Zero, out bool outOfDate);
            outOfDate.Should().BeFalse();
            Runtime.FrameCapture!.Request();
            commands.Begin();
            if (camera is null)
            {
                Runtime.RecordSpritesFrame(commands, (int)image, [], Matrix4x4.Identity, Clear, view, planet);
            }
            else
            {
                Runtime.RecordSpritesFrame(commands, (int)image, [], camera, Clear, view, planet);
            }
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
        private readonly uint _width;
        private readonly uint _height;

        public Scene(
            bool validation = false, VkFormatPublic format = VkFormatPublic.B8G8R8A8_SRgb,
            uint width = Width, uint height = Height)
        {
            _width = width;
            _height = height;
            Target = new OffscreenTarget(width, height, format, validation);
            _layout = new SpriteDescriptorSetLayout(Target.Device);
            Planet = new PlanetBackdrop(
                Target.Device, Target.Allocator, Target.RenderPass, format, _layout, Path.Combine(Repository.Root, "assets"));
        }

        public OffscreenTarget Target { get; }
        public PlanetBackdrop Planet { get; }

        /// <param name="seed">Which planet.</param>
        /// <param name="time">When.</param>
        /// <param name="pictureFor">The window the picture of the planet is drawn for, when it is not the one shown.</param>
        public uint[] Draw(uint seed, double time, (uint Width, uint Height)? pictureFor = null)
        {
            Planet.Seed = seed;
            Planet.Time = time;
            (uint width, uint height) = pictureFor ?? (_width, _height);
            return Target.Draw(c => Planet.Record(c, _width, _height), before: c => Planet.Prepare(c, width, height));
        }

        /// <summary>The planet right at the pixels of the window, without its picture, its air and the sky.</summary>
        public unsafe uint[] DrawPlanetAlone(uint seed, double time, float scale)
        {
            string shaders = Path.Combine(Repository.Root, "assets", "shaders");
            using VulkanShaderModule vertex =
                VulkanShaderModule.LoadFromFile(Target.Device, Path.Combine(shaders, "clearcolor.vert.spv"));
            using VulkanShaderModule fragment =
                VulkanShaderModule.LoadFromFile(Target.Device, Path.Combine(shaders, "planet.frag.spv"));
            using var layout = new VulkanPipelineLayout(
                Target.Device, pushConstantRanges: [new(VkShaderStageFlagsPublic.Fragment, 0, PlanetConstants.Size)]);
            using var pipeline = new VulkanGraphicsPipeline(Target.Device, layout, Target.RenderPass, vertex, fragment);
            PlanetConstants constants = PlanetConstants.For(_width, _height, seed, time, targetEncodes: true);
            constants.Radius *= scale;
            return Target.Draw(commands =>
            {
                PlanetConstants pushed = constants;
                VkApi.vkCmdBindPipeline(
                    commands.Handle, VkPipelineBindPoint.VK_PIPELINE_BIND_POINT_GRAPHICS, pipeline.Handle);
                VkApi.vkCmdPushConstants(
                    commands.Handle, layout.Handle, VkShaderStageFlags.VK_SHADER_STAGE_FRAGMENT_BIT, 0,
                    PlanetConstants.Size, &pushed);
                VkApi.vkCmdDraw(commands.Handle, vertexCount: 3, instanceCount: 1, firstVertex: 0, firstInstance: 0);
            });
        }

        /// <summary>
        /// How far the steps from pixel to pixel lie apart in two pictures, well inside the planet. The air lies over
        /// the shown one as a soft light, which has hardly any steps.
        /// </summary>
        public double EdgesApart(uint[] one, uint[] other)
        {
            PlanetConstants planet = PlanetConstants.For(_width, _height, seed: 0, seconds: 0.0, targetEncodes: true);
            double apart = 0.0;
            for (int y = 1; y < _height; y++)
            {
                for (int x = 1; x < _width; x++)
                {
                    if (Vector2.Distance(new Vector2(x, y), new Vector2(planet.CentreX, planet.CentreY)) > 0.8f * planet.Radius)
                    {
                        continue;
                    }
                    int at = y * (int)_width + x;
                    apart += Math.Abs(Step(one, at, 1) - Step(other, at, 1));
                    apart += Math.Abs(Step(one, at, (int)_width) - Step(other, at, (int)_width));
                }
            }
            return apart;

            static int Step(uint[] picture, int at, int back) => Green(picture[at]) - Green(picture[at - back]);

            static int Green(uint pixel) => (int)((pixel >> 8) & 0xFF);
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
