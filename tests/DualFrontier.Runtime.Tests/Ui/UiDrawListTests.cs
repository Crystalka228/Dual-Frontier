using System.Runtime.CompilerServices;
using AwesomeAssertions;
using DualFrontier.Runtime.Ui;
using Xunit;

namespace DualFrontier.Runtime.Tests.Ui;

/// <summary>The instances a drawing comes to, in pixels of a window.</summary>
public sealed class UiDrawListTests
{
    private static readonly UiColour Blue = new(0x45C8FF80);
    private static readonly UiTextStyle Text = new(UiFont.Text, 15f);

    /// <summary>The sizes stand as constants where the driver is told of them.</summary>
    [Fact]
    public void What_goes_to_the_card_has_the_size_the_pipeline_names()
    {
        Unsafe.SizeOf<UiInstance>().Should().Be(UiInstance.Size);
        Unsafe.SizeOf<UiPushConstants>().Should().Be(UiPushConstants.Size);
    }

    [Fact]
    public void Primitives_lie_in_the_order_of_the_calls()
    {
        UiDrawList list = Drawn(1280, 720, canvas =>
        {
            canvas.Fill(new UiRect(1f, 2f, 3f, 4f), Blue);
            canvas.Text("a", 10f, 20f, Text, Blue);
            canvas.Border(new UiRect(5f, 6f, 70f, 80f), 1f, Blue, new UiCut(9f, 4f));
            canvas.Line(0f, 0f, 30f, 10f, 2f, Blue);
        });

        list.Instances.ToArray().Select(instance => instance.Primitive).Should().Equal(
            UiPrimitive.Filled, UiPrimitive.Glyph, UiPrimitive.Border, UiPrimitive.Slanted);
        Rect(list.Instances[0]).Should().Be((1f, 2f, 3f, 4f));
        list.Instances[0].Colour.Should().Be(0x80FFC845, "the card reads red from the lowest byte");
        list.Instances[2].Thickness.Should().Be(4);
        list.Instances[2].CutTopLeft.Should().Be(9);
        list.Instances[2].CutBottomRight.Should().Be(4);
    }

    [Fact]
    public void Neighbours_meet_without_a_seam_in_a_scaled_window()
    {
        UiDrawList list = Drawn(1024, 768, canvas =>
        {
            for (int row = 0; row < 10; row++)
            {
                canvas.Fill(new UiRect(41f, 173f + row * 47f, 745f, 47f), Blue);
            }
        });

        for (int row = 1; row < 10; row++)
        {
            UiInstance above = list.Instances[row - 1];
            list.Instances[row].Top.Should().Be(above.Top + above.Height);
        }
        list.Instances[0].Top.Should().Be(234f, "96 pixels lie above the design, and 173 times 0.8 is 138.4");
    }

    [Theory]
    [InlineData(1280u, 720u, 1f)]
    [InlineData(1024u, 768u, 1f)]
    [InlineData(1920u, 1080u, 2f)]
    [InlineData(2560u, 1440u, 2f)]
    public void Thin_lines_are_equally_thick_wherever_they_lie(uint width, uint height, float pixels)
    {
        UiDrawList list = Drawn(width, height, canvas =>
        {
            for (int row = 0; row < 10; row++)
            {
                canvas.Line(0f, 100f + row * 47.3f, 100f, 100f + row * 47.3f, 1f, Blue);
                canvas.Fill(new UiRect(100f + row * 47.3f, 0f, 1f, 100f), Blue);
            }
        });

        foreach (UiInstance instance in list.Instances)
        {
            MathF.Min(instance.Width, instance.Height).Should().Be(pixels);
        }
    }

    [Theory]
    [InlineData(1280u, 720u)]
    [InlineData(1024u, 768u)]
    public void The_pen_moves_as_far_as_the_text_was_measured(uint width, uint height)
    {
        const string text = "Weather Contracts: загрузится AV";
        float pen = 0f;
        UiDrawList list = Drawn(width, height, canvas => pen = canvas.Text(text, 69f, 40f, Text, Blue));

        pen.Should().BeApproximately(69f + UiFiles.Fonts.Measure(text, Text), 0.01f);
        list.Count.Should().Be(text.Count(letter => letter != ' '));
    }

    [Fact]
    public void Text_without_room_ends_in_an_ellipsis()
    {
        const string text = "Weather Contracts";
        float room = UiFiles.Fonts.Measure(text, Text) - 1f;
        float pen = 0f;

        Drawn(1280, 720, canvas => pen = canvas.Text(text, 0f, 40f, Text, Blue, room));
        pen.Should().BeLessThanOrEqualTo(room).And.BeGreaterThan(room - 20f);

        Drawn(1280, 720, canvas => pen = canvas.Text(text, 0f, 40f, Text, Blue, 2f)).Count.Should().Be(0);
        pen.Should().Be(0f, "there is no room for the ellipsis either");
    }

    [Theory]
    [InlineData("one two three four", 1, "one two t…")]
    [InlineData("one two three four", 2, "one two|three four")]
    [InlineData("one\ntwo three four", 1, "one…")]
    [InlineData("one two th\nfour", 1, "one two…")]
    [InlineData("one", 3, "one")]
    public void Wrapped_text_says_when_it_is_cut(string text, int maxLines, string lines)
    {
        var style = new UiTextStyle(UiFont.Mono, 10f);
        var canvas = new RecordingCanvas(UiFiles.Fonts);

        int count = canvas.WrappedText(text, 0f, 10f, 12f, 60.01f, maxLines, style, Blue);

        IEnumerable<string> found = canvas.All.GroupBy(drawn => drawn.Area.Bottom)
            .Select(line => string.Concat(line.Select(drawn => drawn.Shown)));
        string.Join('|', found).Should().Be(lines);
        count.Should().Be(lines.Split('|').Length);
    }

    [Fact]
    public void What_lies_outside_takes_no_place()
    {
        UiDrawList list = Drawn(1280, 720, canvas =>
        {
            canvas.Fill(new UiRect(-20f, 0f, 20f, 20f), Blue);
            canvas.Fill(new UiRect(0f, 720f, 20f, 20f), Blue);
            canvas.Fill(new UiRect(10f, 10f, 0f, 20f), Blue);
            canvas.Clip(new UiRect(100f, 100f, 50f, 50f));
            canvas.Text("Weather", 0f, 120f, Text, Blue);
            canvas.Line(0f, 0f, 90f, 90f, 1f, Blue);
        });

        list.Count.Should().Be(0);
        list.Runs.Length.Should().Be(0);
    }

    [Fact]
    public void A_clip_area_bounds_what_is_drawn_until_it_ends()
    {
        var area = new UiRect(100f, 100f, 50f, 50f);
        UiDrawList list = Drawn(1920, 1080, canvas =>
        {
            canvas.Fill(canvas.Window, Blue);
            canvas.Clip(area);
            canvas.Fill(canvas.Window, Blue);
            canvas.Fill(canvas.Window, Blue);
            canvas.Unclip();
            canvas.Fill(canvas.Window, Blue);
        });

        var window = new UiPixelArea(0, 0, 1920, 1080);
        list.Runs.ToArray().Should().Equal(
            new UiRun(0, 1, window), new UiRun(1, 2, new UiPixelArea(150, 150, 225, 225)), new UiRun(3, 1, window));
    }

    [Fact]
    public void A_drawing_that_is_too_large_is_refused_by_name()
    {
        var list = new UiDrawList(UiFiles.Fonts, capacity: 2);
        list.Begin(UiViewport.Fit(1280, 720));

        Action draw = () => list.Text("abc", 0f, 20f, Text, Blue);

        draw.Should().Throw<InvalidOperationException>().WithMessage("*More than 2 primitives*");
    }

    [Theory]
    [InlineData(1280u, 720u)]
    [InlineData(1024u, 768u)]
    public void Drawing_anew_allocates_nothing(uint width, uint height)
    {
        var list = new UiDrawList(UiFiles.Fonts, capacity: 4096);
        var view = new SampleView();
        UiViewport viewport = UiViewport.Fit(width, height);

        AllocatedBytes.LeastOf(Draw).Should().Be(0);

        void Draw()
        {
            list.Begin(viewport);
            view.Draw(list);
            list.End();
        }
    }

    [Theory]
    [InlineData(1280u, 720u)]
    [InlineData(1024u, 768u)]
    public void The_recording_canvas_moves_the_pen_like_the_real_one(uint width, uint height)
    {
        float real = 0f;
        UiDrawList list = Drawn(width, height, canvas => real = canvas.Text("Weather Contracts", 5f, 40f, Text, Blue, 60f));
        var recorder = new RecordingCanvas(UiFiles.Fonts, width, height);

        float recorded = recorder.Text("Weather Contracts", 5f, 40f, Text, Blue, 60f);

        recorded.Should().BeApproximately(real, 0.001f);
        recorder.Window.Should().Be(list.Window);
        recorder.Texts.Should().ContainSingle().Which.Should().StartWith("Weath").And.EndWith("…");
        recorder.ToString().Should().Be(
            $"text 5,29.65 {recorder.All[0].Area.Width:0.##}x10.35 #45c8ff80 Text 15 \"{recorder.All[0].Shown}\"");
    }

    private static UiDrawList Drawn(uint width, uint height, Action<IUiCanvas> draw)
    {
        var list = new UiDrawList(UiFiles.Fonts, capacity: 256);
        list.Begin(UiViewport.Fit(width, height));
        draw(list);
        list.End();
        return list;
    }

    private static (float Left, float Top, float Width, float Height) Rect(UiInstance instance)
        => (instance.Left, instance.Top, instance.Width, instance.Height);
}
