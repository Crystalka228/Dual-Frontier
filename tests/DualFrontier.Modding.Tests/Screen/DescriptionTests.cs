using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using DualFrontier.Contracts.Modding;
using DualFrontier.Launcher.ModMenu;
using DualFrontier.Modding.Tests.Menu;
using DualFrontier.Runtime.Input;
using DualFrontier.Tests.Shared;
using Xunit;

namespace DualFrontier.Modding.Tests.Screen;

/// <summary>What a mod says about itself, under its id in the details.</summary>
[Collection("GameLoopSerial")]
public sealed class DescriptionTests
{
    private const string Subject = "tests.described";

    [Fact]
    public void TheDescription_IsInTheLanguageOfTheMenu()
    {
        const string English = "It brings beds into the scene.";
        const string Russian = "Он добавляет на сцену кровати.";
        foreach (Language language in ScreenHarness.Languages)
        {
            using ScreenHarness screen = With(Scenes.Described(English, Russian), language);
            string said = language == Language.Russian ? Russian : English;

            screen.Picture.Details!.Description.Should().Be(said);
            RecordingCanvas canvas = screen.Draw();
            Drawn line = canvas.All.Single(drawn => drawn.Shown == said);
            line.Colour.Should().Be(MenuStyle.Body);
            line.Area.Left.Should().Be(MenuLayout.Details.Left);
            line.Area.Top.Should().BeGreaterThan(canvas.All.Single(drawn => drawn.Shown == $"{Subject} 0.1.0").Area.Bottom);
        }
    }

    [Fact]
    public void ADescriptionOfOneText_OrOfAnotherLanguage_IsShownAsItIs_InOneLineOfWords()
    {
        using ScreenHarness screen = With(new ModDescription { ForAll = " One text.\r\nAnd a second line. " }, Language.Russian);

        screen.Picture.Details!.Description.Should().Be("One text. And a second line.");
    }

    [Fact]
    public void ALongOne_GivesWayBeforeAReasonDoes()
    {
        foreach (Language language in ScreenHarness.Languages)
        {
            using ScreenHarness screen = Scenes.All["described"](language);
            string[] reasons = [.. screen.Picture.Details!.Boxes.Single(box => box.Weight == DetailsWeight.Reasons).Sentences];
            RecordingCanvas canvas = screen.Draw();

            Drawn[] lines = DescriptionLines(canvas);
            lines.Length.Should().BeInRange(3, 7, "a long one keeps what it has room for");
            lines[^1].Shown.Should().EndWith("…");
            string read = string.Join(' ', canvas.Texts);
            foreach (string reason in reasons)
                read.Should().Contain(reason);
        }
    }

    /// <summary>The order: its lines beyond three, then whatever else gives way, and last all but one of those.</summary>
    [Fact]
    public void NothingOfAReason_IsLeftOut_WhileTheDescriptionHasMoreThanThreeLines()
    {
        var painter = new DetailsPainter();
        var seen = new HashSet<int>();
        for (int count = 1; count <= 14; count++)
        {
            string[] reasons = [.. Enumerable.Range(1, count).Select(i => $"Reason {i} why this mod cannot be turned on now.")];
            var box = new DetailsBox(Tone.Warning, "Why not", reasons)
            {
                Weight = DetailsWeight.Reasons,
                More = [.. Enumerable.Range(1, count).Select(i => $"and {i} more")],
            };
            (int lines, string read) = Draw(box);

            seen.Add(lines);
            if (lines > 3)
                reasons.All(read.Contains).Should().BeTrue($"{count} reasons beside {lines} lines");
        }
        seen.Should().Contain(3).And.OnlyContain(lines => lines >= 3 && lines <= 8);

        // Nothing is left to give way, so the description keeps one line of the three.
        var tall = new DetailsBox(Tone.Warning, "Why not", [string.Join(' ', Enumerable.Repeat("reason", 100))])
        {
            Weight = DetailsWeight.Reasons,
        };
        Draw(tall, tall, tall).Lines.Should().Be(1);

        (int Lines, string Read) Draw(params DetailsBox[] boxes)
        {
            var canvas = new RecordingCanvas(ScreenHarness.Fonts);
            painter.Draw(canvas, new MenuDetails("Name", "id", boxes, [])
            {
                Description = string.Join(' ', Enumerable.Repeat("described", 80)),
            });
            return (
                canvas.All.Count(drawn => drawn.Shown is { } shown && shown.StartsWith("described")),
                string.Join(' ', canvas.Texts));
        }
    }

    [Fact]
    public void WithoutOne_NothingIsShown()
    {
        using ScreenHarness none = With(ModDescription.None, Language.English);
        using ScreenHarness said = With(Scenes.Described("Beds.", "Кровати."), Language.English);

        none.Picture.Details!.Description.Should().BeEmpty();
        DescriptionLines(none.Draw()).Should().BeEmpty();
        Author(none).Should().BeLessThan(Author(said), "what follows the id moves up by its place");

        static float Author(ScreenHarness screen)
            => screen.Draw().All.Single(drawn => drawn.Shown == screen.Texts[MenuText.Author]).Area.Top;
    }

    // Beside the list and in the colour of its own: the sentences of a box are brighter.
    private static Drawn[] DescriptionLines(RecordingCanvas canvas) =>
    [
        .. canvas.All.Where(drawn => drawn.Style == MenuStyle.Sentence && drawn.Colour == MenuStyle.Body
            && drawn.Area.Left == MenuLayout.Details.Left && drawn.Area.Top < MenuLayout.Footer.Top),
    ];

    private static ScreenHarness With(ModDescription description, Language language)
    {
        MenuHarness mods = Scenes.Game();
        mods.Put(Scenes.Manifest(Subject, "Beds", description: description));
        return Scenes.Open(new ScreenHarness(mods, language)).GoTo(Subject);
    }
}
