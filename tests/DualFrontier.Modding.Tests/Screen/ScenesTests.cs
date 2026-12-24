using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using DualFrontier.Launcher.ModMenu;
using DualFrontier.Runtime.Ui;
using DualFrontier.Tests.Shared;
using Xunit;

namespace DualFrontier.Modding.Tests.Screen;

/// <summary>What holds of every state of the menu, in both languages and in windows of several proportions.</summary>
[Collection("GameLoopSerial")]
public sealed class ScenesTests
{
    public static TheoryData<string> Names => new(Scenes.All.Keys);

    [Theory]
    [MemberData(nameof(Names))]
    public void NothingLeavesItsPlace(string scene)
    {
        foreach (Language language in ScreenHarness.Languages)
        {
            using ScreenHarness screen = Scenes.All[scene](language);
            foreach ((uint, uint) window in new[] { (1280u, 720u), (1920u, 1080u), (1024u, 768u), (1720u, 720u) })
            {
                screen.Window = window;
                RecordingCanvas canvas = screen.Draw();
                foreach (Drawn drawn in canvas.All)
                {
                    UiRect room = drawn.Clip ?? canvas.Window;
                    string what = $"{language} {window}: {drawn}";
                    drawn.Area.Left.Should().BeGreaterThanOrEqualTo(canvas.Window.Left, what);
                    drawn.Area.Right.Should().BeLessThanOrEqualTo(room.Right + 0.5f, what);
                    if (drawn.Clip is null)
                        drawn.Area.Bottom.Should().BeLessThanOrEqualTo(canvas.Window.Bottom + 0.5f, what);
                }
                if (screen.Screen.IsOpen)
                    ThePartsKeepToThemselves(canvas);
            }
        }
    }

    /// <summary>
    /// A text of the engine that is cut is a mistake of the layout. Cut may be what comes from elsewhere: a name, an
    /// id, a path, the text of an exception.
    /// </summary>
    [Theory]
    [MemberData(nameof(Names))]
    public void NoTextOfTheEngineIsCut(string scene)
    {
        foreach (Language language in ScreenHarness.Languages)
        {
            IEnumerable<string> own = (language == Language.Russian ? RussianTexts.Table : EnglishTexts.Table).Values
                .SelectMany(text => text.Split(MenuTexts.FormSeparator)).Where(text => !text.Contains('{'));
            using ScreenHarness screen = Scenes.All[scene](language);

            string[] cut = screen.Draw().All
                .Where(drawn => drawn.Shown is { } shown && shown.EndsWith('…'))
                .Select(drawn => drawn.Shown![..^1].TrimEnd())
                .Where(start => start.Length > 3 && own.Any(text => text.Contains(start) && !text.EndsWith('…')))
                .ToArray();

            cut.Should().BeEmpty();
        }
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void NoPlaceIsLeftUnfilled(string scene)
    {
        foreach (Language language in ScreenHarness.Languages)
        {
            using ScreenHarness screen = Scenes.All[scene](language);

            screen.Draw().Texts.Should().NotContain(text => Regex.IsMatch(text, @"\{\d\}|\|") && !text.Contains("LineNumber"));
        }
    }

    private static void ThePartsKeepToThemselves(RecordingCanvas canvas)
    {
        // The texts beside the list end above the footer, and those of the footer before the buttons.
        foreach (Drawn text in canvas.All.Where(drawn => drawn.Shown is { Length: > 0 }))
        {
            if (text.Area.Left >= MenuLayout.Details.Left && text.Area.Top > MenuLayout.Header.Bottom && text.Area.Top < MenuLayout.Footer.Top)
            {
                text.Area.Bottom.Should().BeLessThanOrEqualTo(MenuLayout.Footer.Top - 6f, text.ToString());
                text.Area.Right.Should().BeLessThanOrEqualTo(MenuLayout.Details.Right + 0.5f, text.ToString());
            }
            if (text.Area.Left == MenuLayout.NameLeft && text.Area.Top > MenuLayout.Footer.Top)
                text.Area.Right.Should().BeLessThan(MenuLayout.Secondary.Left, text.ToString());
        }
    }
}
