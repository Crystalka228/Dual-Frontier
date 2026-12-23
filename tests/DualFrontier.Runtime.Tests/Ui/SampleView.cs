using DualFrontier.Runtime.Ui;

namespace DualFrontier.Runtime.Tests.Ui;

/// <summary>Everything a canvas can draw, once. <c>sample-view.png</c> is its picture.</summary>
internal sealed class SampleView : IUiView
{
    private static readonly UiColour Ground = UiColour.Rgb(0x081423);
    private static readonly UiColour Edge = UiColour.Rgb(0x23557F);
    private static readonly UiColour High = UiColour.Rgb(0xE8F5FF);
    private static readonly UiColour Accent = UiColour.Rgb(0x45C8FF);
    private static readonly UiFont[] Fonts = Enum.GetValues<UiFont>();

    public ulong Revision { get; set; } = 1;

    /// <summary>How often it was asked to draw.</summary>
    public int Drawings { get; private set; }

    public void Draw(IUiCanvas canvas)
    {
        Drawings++;
        canvas.Fill(canvas.Window, new UiColour(0x204060FF));
        var panel = new UiRect(40f, 40f, 1200f, 640f);
        var cut = new UiCut(20f, 20f);
        canvas.Fill(panel, Ground, cut);

        for (int i = 0; i < Fonts.Length; i++)
        {
            float baseline = 90f + i * 40f;
            canvas.Text("Weather AV 0.1.0 «Мод» Їжак →", 70f, baseline, new UiTextStyle(Fonts[i], 14f), High);
            canvas.Text("Тик 1204", 400f, baseline, new UiTextStyle(Fonts[i], 26f, 1f), Accent);
        }

        var text = new UiTextStyle(UiFont.Text, 15f);
        canvas.WrappedText(
            "Система ExampleSystem читает компонент ManaComponent, но не объявила его. 中 is a box.",
            70f, 430f, 20f, 300f, maxLines: 5, text, High);
        canvas.Text("dualfrontier.weather.contracts", 70f, 540f, new UiTextStyle(UiFont.Mono, 12f), Accent, maxWidth: 120f);

        canvas.Line(640f, 60f, 640f, 660f, 1f, Edge);
        canvas.Line(660f, 60f, 760f, 160f, 1f, Accent);
        canvas.Line(660f, 160f, 760f, 110f, 4f, Accent);
        canvas.Border(new UiRect(780f, 60f, 100f, 40f), 1f, Accent);
        canvas.Border(new UiRect(900f, 60f, 100f, 40f), 3f, Accent, new UiCut(9f, 9f));
        canvas.Fill(new UiRect(1020f, 60f, 100f, 40f), Accent, new UiCut(9f, 9f));
        canvas.Text("Apply", 1045f, 86f, new UiTextStyle(UiFont.SemiboldText, 15f), Ground);
        canvas.Fill(new UiRect(780f, 120f, 200f, 60f), Accent.Fade(0.25f));

        canvas.Clip(new UiRect(660f, 200f, 200f, 100f));
        for (int i = 0; i < 8; i++)
        {
            canvas.Fill(new UiRect(650f, 190f + i * 20f, 300f, 19f), Edge);
            canvas.Text("clipped", 655f, 204f + i * 20f, text, High);
        }
        canvas.Unclip();
        canvas.Border(panel, 1f, Edge, cut);
    }
}
