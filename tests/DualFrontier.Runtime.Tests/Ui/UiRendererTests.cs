using System.Numerics;
using System.Runtime.CompilerServices;
using AwesomeAssertions;
using DualFrontier.Runtime.Assets;
using DualFrontier.Runtime.Diagnostic;
using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Sprite;
using DualFrontier.Runtime.Ui;
using DualFrontier.Runtime.Window;
using Xunit;

namespace DualFrontier.Runtime.Tests.Ui;

/// <summary>Views drawn by the real pipeline into an off-screen image, on whatever device the host has.</summary>
public sealed class UiRendererTests
{
    private const uint Width = 1280;
    private const uint Height = 720;

    // The text of a hardware card and of the software driver differ by this much.
    private const int Tolerance = 8;

    /// <summary>
    /// A picture that differs is left beside the test assembly. When the change is wanted, it replaces
    /// <c>sample-view.png</c> in the source folder of this test.
    /// </summary>
    [RequiresVulkanFact]
    public void The_sample_view_looks_like_its_picture()
    {
        using var scene = new Scene();

        uint[] pixels = scene.Draw(new SampleView());

        string seen = Path.Combine(AppContext.BaseDirectory, "sample-view.seen.png");
        byte[] rgba = System.Runtime.InteropServices.MemoryMarshal.AsBytes(pixels.AsSpan()).ToArray();
        File.WriteAllBytes(seen, PngEncoder.EncodeRgba8((int)Width, (int)Height, rgba));
        PngImage wanted = PngDecoder.DecodeFile(
            Path.Combine(Repository.Root, "tests", "DualFrontier.Runtime.Tests", "Ui", "sample-view.png"));
        int different = 0;
        for (int i = 0; i < rgba.Length; i++)
        {
            different += Math.Abs(rgba[i] - wanted.PixelsRgba8[i]) > Tolerance ? 1 : 0;
        }
        different.Should().Be(0, $"{seen} shows what was drawn");
    }

    /// <summary>
    /// A colour that is written as given is right on one kind of target only, and which kind a surface offers is
    /// not the game's to choose.
    /// </summary>
    [RequiresVulkanTheory]
    [InlineData((int)VkFormatPublic.R8G8B8A8_SRgb)]
    [InlineData((int)VkFormatPublic.B8G8R8A8_SRgb)]
    [InlineData((int)VkFormatPublic.R8G8B8A8_UNorm)]
    [InlineData((int)VkFormatPublic.B8G8R8A8_UNorm)]
    public void An_opaque_colour_arrives_as_it_was_given_on_every_target(int format)
    {
        using var scene = new Scene((VkFormatPublic)format);
        uint[] colours = [0x081423, 0x15314D, 0x86A9C9, 0x45C8FF, 0xFFFFFF];

        uint[] pixels = scene.Draw(new View(canvas =>
        {
            for (int i = 0; i < colours.Length; i++)
            {
                canvas.Fill(new UiRect(i * 10f, 0f, 10f, 10f), UiColour.Rgb(colours[i]));
            }
        }));

        for (int i = 0; i < colours.Length; i++)
        {
            Difference(PixelAt(pixels, i * 10 + 5, 5), colours[i]).Should().BeLessThanOrEqualTo(1);
        }
    }

    [RequiresVulkanFact]
    public void Text_is_equally_heavy_on_both_kinds_of_target()
    {
        double encoded = Ink(VkFormatPublic.R8G8B8A8_SRgb);
        double stored = Ink(VkFormatPublic.R8G8B8A8_UNorm);

        (encoded / stored).Should().BeInRange(0.85, 1.15);

        static double Ink(VkFormatPublic format)
        {
            using var scene = new Scene(format);
            uint[] pixels = scene.Draw(new View(canvas => canvas.Text(
                "Weather Contracts загрузится", 10f, 30f, new UiTextStyle(UiFont.Text, 15f), UiColour.Rgb(0xFFFFFF))));
            return pixels.Sum(pixel => (double)(pixel & 0xFF));
        }
    }

    [RequiresVulkanFact]
    public void Shapes_cover_the_pixels_they_name_and_no_other()
    {
        using var scene = new Scene();
        UiColour white = UiColour.Rgb(0xFFFFFF);

        uint[] pixels = scene.Draw(new View(canvas =>
        {
            canvas.Fill(new UiRect(10f, 10f, 20f, 20f), white);
            canvas.Border(new UiRect(40f, 10f, 400f, 300f), 1f, white, new UiCut(20f, 0f));
            canvas.Clip(new UiRect(500f, 10f, 5f, 5f));
            canvas.Fill(canvas.Window, white);
            canvas.Unclip();
            canvas.Line(520f, 10f, 540f, 10f, 1f, white);
        }));

        Lit(10, 10).Should().BeTrue();
        Lit(29, 29).Should().BeTrue();
        Lit(9, 10).Should().BeFalse();
        Lit(30, 29).Should().BeFalse();

        Enumerable.Range(60, 380).All(x => Lit(x, 10)).Should().BeTrue("the upper edge begins behind the cut");
        Enumerable.Range(30, 280).All(y => Lit(40, y)).Should().BeTrue();
        Enumerable.Range(10, 300).All(y => Lit(439, y)).Should().BeTrue();
        Enumerable.Range(40, 400).All(x => Lit(x, 309)).Should().BeTrue();
        Lit(40, 10).Should().BeFalse("the corner is cut off");
        Lit(50, 20).Should().BeTrue("the cut has an edge of its own");
        Lit(240, 150).Should().BeFalse("a border is empty inside");
        Lit(41, 200).Should().BeFalse();

        Lit(500, 10).Should().BeTrue();
        Lit(504, 14).Should().BeTrue();
        Lit(505, 14).Should().BeFalse("the clip area ends here");
        Lit(530, 10).Should().BeTrue();
        Lit(530, 9).Should().BeFalse();
        Lit(530, 11).Should().BeFalse();

        bool Lit(int x, int y) => (PixelAt(pixels, x, y) & 0xFF) > 100;
    }

    [RequiresVulkanFact]
    public void Nothing_is_made_before_the_first_view_and_nothing_new_for_a_later_one()
    {
        using var scene = new Scene();
        ulong before = scene.Target.Allocator.UsedBytes;
        scene.Renderer.BeginLoading();
        scene.Renderer.FinishLoading();
        scene.Renderer.IsMade.Should().BeFalse();
        scene.Target.Allocator.UsedBytes.Should().Be(before);

        scene.Draw(new SampleView());
        ulong made = scene.Target.Allocator.UsedBytes;
        made.Should().BeGreaterThan(before);

        for (int i = 0; i < 20; i++)
        {
            scene.Draw(new SampleView());
        }
        scene.Target.Allocator.UsedBytes.Should().Be(made);
    }

    [RequiresVulkanFact]
    public void A_view_draws_again_only_when_it_or_the_window_has_changed()
    {
        using var scene = new Scene();
        var view = new SampleView();

        uint[] first = scene.Draw(view);
        scene.Draw(view).Should().Equal(first);
        view.Drawings.Should().Be(1);

        view.Revision++;
        scene.Draw(view);
        view.Drawings.Should().Be(2);

        scene.Target.Draw(commands => scene.Renderer.Record(commands, view, 640, 360));
        view.Drawings.Should().Be(3);

        scene.Draw(new View(_ => { }));
        scene.Draw(view).Should().Equal(first);
        view.Drawings.Should().Be(4);
    }

    [RequiresVulkanFact]
    public void An_unchanged_view_allocates_nothing()
    {
        using var scene = new Scene();
        var view = new SampleView();
        long allocated = -1;

        scene.Target.Draw(commands =>
        {
            allocated = AllocatedBytes.LeastOf(() => scene.Renderer.Record(commands, view, Width, Height));
        });

        allocated.Should().Be(0);
    }

    [RequiresVulkanFact]
    public void A_new_drawing_is_refused_while_the_last_one_is_not_submitted()
    {
        using var scene = new Scene();
        var view = new SampleView();
        scene.Draw(view);

        scene.Target.Draw(commands =>
        {
            scene.Renderer.Record(commands, view, Width, Height);
            view.Revision++;
            Action again = () => scene.Renderer.Record(commands, view, Width, Height);
            again.Should().Throw<InvalidOperationException>().WithMessage("*not submitted*");
        });

        scene.Invoking(s => s.Draw(view)).Should().NotThrow();
    }

    [RequiresVulkanFact]
    public void A_view_that_throws_halfway_is_drawn_from_the_beginning_the_next_time()
    {
        using var scene = new Scene();
        var view = new SampleView();
        uint[] whole = scene.Draw(view);
        bool fail = true;
        var failing = new View(canvas =>
        {
            canvas.Fill(canvas.Window, UiColour.Rgb(0xFF0000));
            if (fail)
            {
                throw new InvalidOperationException("no");
            }
        });

        scene.Target.Draw(commands => scene.Renderer.Invoking(r => r.Record(commands, failing, Width, Height))
            .Should().Throw<InvalidOperationException>().WithMessage("no"));
        scene.Draw(view).Should().Equal(whole);

        fail = false;
        PixelAt(scene.Draw(failing), 5, 5).Should().Be(0xFF0000);
    }

    /// <summary>A view can hold all of a game that has ended, and nothing else says that it was the last one.</summary>
    [RequiresDisplayFact]
    public void A_view_that_is_no_longer_drawn_is_let_go()
    {
        using Runtime runtime = Runtime.Create(new RuntimeOptions
        {
            Window = new WindowOptions { Title = "Let go", Width = 400, Height = 300 },
        });
        using VulkanCommandBuffer commands = runtime.GraphicsCommandPool.AllocateBuffer();
        WeakReference view = RecordAViewOnce(runtime, commands);

        RecordFrame(runtime, commands, view: null);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        view.IsAlive.Should().BeFalse();
    }

    [RequiresVulkanFact]
    public void A_missing_file_is_named_before_the_first_view()
    {
        using var empty = new TempDirectory();
        using var scene = new Scene(assetRoot: empty.Path);
        scene.Renderer.BeginLoading();

        Action finish = scene.Renderer.FinishLoading;

        finish.Should().Throw<Core.Interop.CannotStartException>().WithMessage("*ui.dfatlas*");
    }

    [RequiresVulkanValidationFact]
    public void The_validation_layer_has_nothing_to_say_about_views()
    {
        ValidationLog log;
        using (var scene = new Scene(enableValidation: true))
        {
            log = scene.Target.Log!;
            var view = new SampleView();
            for (int i = 0; i < 3; i++)
            {
                scene.Draw(view);
                scene.Draw(new View(canvas => canvas.Clip(default)));
            }
        }

        log.Snapshot().Should().BeEmpty();
    }

    [RequiresVulkanValidationFact]
    public void A_first_view_that_finds_no_memory_leaves_nothing_behind()
    {
        // Room for the staging copy of the atlas and not for the instances after it.
        ulong staging = (ulong)UiAtlas.Load(UiFiles.Atlas).Texels.Length;
        ulong left = staging + (UiRenderer.Capacity * UiInstance.Size / 2);
        ValidationLog log;
        using (var scene = new Scene(enableValidation: true))
        {
            log = scene.Target.Log!;
            using var full = new VulkanBuffer(
                scene.Target.Device, scene.Target.Allocator, (64UL * 1024 * 1024) - left - scene.HostBytes(),
                VkMemoryPropertyFlagsPublic.HostVisible | VkMemoryPropertyFlagsPublic.HostCoherent,
                VkBufferUsageFlagsPublic.VertexBuffer);

            scene.Invoking(s => s.Draw(new SampleView()))
                .Should().Throw<InvalidOperationException>().WithMessage("*exhausted*");
            scene.Renderer.IsMade.Should().BeFalse();
        }

        // The command buffer that was being recorded is the test's own.
        log.Snapshot().Should().NotContain(
            message => message.Message.Contains("VkPipeline") || message.Message.Contains("VkImage")
                || message.Message.Contains("VkBuffer") || message.Message.Contains("VkSampler")
                || message.Message.Contains("VkShaderModule") || message.Message.Contains("VkDescriptorPool"));
    }

    // In a frame of its own, or the caller's would hold the view.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RecordAViewOnce(Runtime runtime, VulkanCommandBuffer commands)
    {
        var view = new SampleView();
        RecordFrame(runtime, commands, view);
        view.Drawings.Should().Be(1);
        return new WeakReference(view);
    }

    private static void RecordFrame(Runtime runtime, VulkanCommandBuffer commands, IUiView? view)
    {
        commands.Reset();
        commands.Begin();
        runtime.RecordSpritesFrame(commands, imageIndex: 0, [], Matrix4x4.Identity, Vector4.One, view);
        commands.End();
    }

    private static uint PixelAt(uint[] pixels, int x, int y)
    {
        uint texel = pixels[(y * (int)Width) + x];
        return ((texel & 0xFF) << 16) | (texel & 0xFF00) | ((texel >> 16) & 0xFF);
    }

    private static int Difference(uint one, uint other)
    {
        int largest = 0;
        for (int shift = 0; shift < 24; shift += 8)
        {
            largest = Math.Max(largest, Math.Abs((int)((one >> shift) & 0xFF) - (int)((other >> shift) & 0xFF)));
        }
        return largest;
    }

    private sealed class View(Action<IUiCanvas> draw) : IUiView
    {
        public ulong Revision => 1;

        public void Draw(IUiCanvas canvas) => draw(canvas);
    }

    private sealed class Scene : IDisposable
    {
        private readonly SpriteDescriptorSetLayout _descriptorSetLayout;

        public Scene(
            VkFormatPublic format = VkFormatPublic.R8G8B8A8_SRgb, bool enableValidation = false, string? assetRoot = null)
        {
            Target = new OffscreenTarget(Width, Height, format, enableValidation);
            _descriptorSetLayout = new SpriteDescriptorSetLayout(Target.Device);
            Renderer = new UiRenderer(
                Target.Device, Target.Allocator, Target.Uploader, Target.RenderPass, format, _descriptorSetLayout,
                assetRoot ?? UiFiles.AssetRoot);
        }

        public OffscreenTarget Target { get; }
        public UiRenderer Renderer { get; }

        public uint[] Draw(IUiView view)
            => Target.Draw(commands => Renderer.Record(commands, view, Width, Height));

        /// <summary>What the target itself has taken of the memory the CPU can see.</summary>
        public ulong HostBytes()
        {
            MemoryAllocation next = Target.Allocator.Allocate(
                1, 1, VkMemoryPropertyFlagsPublic.HostVisible | VkMemoryPropertyFlagsPublic.HostCoherent, uint.MaxValue);
            return next.Offset + 4096;
        }

        public void Dispose()
        {
            Target.Device.WaitIdle();
            Renderer.Dispose();
            _descriptorSetLayout.Dispose();
            Target.Dispose();
        }
    }
}
