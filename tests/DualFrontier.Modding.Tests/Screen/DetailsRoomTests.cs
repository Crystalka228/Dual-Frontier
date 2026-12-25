using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.ECS;
using DualFrontier.Launcher.ModMenu;
using DualFrontier.Modding.Tests.Menu;
using DualFrontier.Runtime.Input;
using DualFrontier.Runtime.Ui;
using DualFrontier.Tests.Shared;
using Xunit;

namespace DualFrontier.Modding.Tests.Screen;

/// <summary>
/// What of the details is drawn when there is no room for all of it. The reason beside a switch that cannot be used is
/// there whatever else there is to say.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class DetailsRoomTests
{
    private const string Subject = "tests.subject";
    private const string User = "tests.user";

    private static readonly (uint, uint)[] Windows = [(1280, 720), (1024, 768), (1920, 1080)];
    private static readonly string LongName = string.Join(' ', Enumerable.Repeat("Unusually Long Name", 6));
    private static readonly string LongId = "author." + string.Join('.', Enumerable.Repeat("long.id.of.a.mod", 5));

    private static readonly Dictionary<string, Func<MenuHarness>> Worlds = new()
    {
        ["the shipped game"] = () => Scenes.Game(),
        ["folders without a mod"] = BrokenFolders,
        ["everything is needed and nothing fits"] = () => Needy(absent: 12, locked: 12, otherVersion: 12),
        ["many locked mods are needed"] = () => Needy(absent: 0, locked: 20, otherVersion: 0),
        ["many mods are needed in another version"] = () => Needy(absent: 1, locked: 1, otherVersion: 20),
        ["a refused mod is needed by a locked one"] = NeededByALockedOne,
    };

    public static TheoryData<string> WorldNames
    {
        get
        {
            var names = new TheoryData<string>(Worlds.Keys);
            foreach (int absent in new[] { 1, 2, 6, 40 })
                names.Add($"absent {absent}");
            foreach (int dependents in new[] { 0, 1, 8 })
                names.Add($"at fault {dependents}");
            return names;
        }
    }

    [Theory]
    [MemberData(nameof(WorldNames))]
    public void TheReasonOfARowThatCannotBeSwitched_IsNeverMissing(string world)
    {
        foreach (Language language in ScreenHarness.Languages)
        {
            using ScreenHarness screen = Open(world, language);
            string[] rows = [.. screen.Picture.List.Items.Where(item => item.Mod is not { CanToggle: true }).Select(item => item.Key)];
            rows.Should().NotBeEmpty();
            foreach (string row in rows)
            {
                screen.GoTo(row);
                DetailsBox reasons = screen.Picture.Details!.Boxes.Single(box => box.Weight == DetailsWeight.Reasons);
                if (screen.Selected.Mod is { } mod)
                    reasons.Title.Should().Be(screen.Texts[mod.IsPendingActive ? MenuText.WhyNotOff : MenuText.WhyNotOn]);
                foreach ((uint, uint) window in Windows)
                {
                    screen.Window = window;
                    string[] drawn = Beside(screen);
                    string what = $"{language} {window} {row}: {string.Join(" / ", drawn)}";
                    drawn.Should().Contain(reasons.Title, what);
                    drawn.Should().Contain(FirstLineOf(reasons.Sentences[0]), what);
                    TheRestIsCounted(screen, reasons, drawn, what);
                }
            }
        }
    }

    /// <summary>The button of a restart takes the foot of the details, and the text ends above it.</summary>
    [Fact]
    public void WithTheButtonOfARestart_TheTextEndsAboveIt()
    {
        foreach (Language language in ScreenHarness.Languages)
        {
            using ScreenHarness screen = Scenes.Open(new ScreenHarness(
                Scenes.WithAFault(Scenes.Game(), string.Join(' ', Enumerable.Repeat("word", 300))), language));
            screen.GoTo(Scenes.Broken);
            screen.Picture.Restart.Should().BeNull("a mod at fault has no restart of its own");

            using ScreenHarness runs = Scenes.Open(new ScreenHarness(Scenes.Game(), language)).GoTo(Scenes.Broken);
            runs.Picture.Restart.Should().NotBeNull();
            Drawn[] text = [.. runs.Draw().All.Where(drawn => drawn.Shown is { Length: > 0 }
                && drawn.Area.Left >= MenuLayout.Details.Left && drawn.Area.Top > MenuLayout.Header.Bottom
                && drawn.Area.Top < MenuLayout.Footer.Top && !MenuLayout.Restart.Contains(drawn.Area.Left, drawn.Area.Top + 2f))];
            text.Should().OnlyContain(drawn => drawn.Area.Bottom <= 541f);
        }
    }

    /// <summary>What a long mod says is more than the smaller room holds, and the button stays where it is.</summary>
    [Fact]
    public void TheSmallerRoom_IsKept_WhateverThereIsToSay()
    {
        var painter = new DetailsPainter();
        for (int sentences = 1; sentences <= 12; sentences++)
        {
            var canvas = new RecordingCanvas(ScreenHarness.Fonts);
            string[] said = [.. Enumerable.Range(1, sentences).Select(i => $"Sentence {i} of a box that says a lot about the mod.")];
            painter.Draw(canvas, new MenuDetails(
                "Name", "id", [new DetailsBox(Tone.Warning, "Remarks", said) { Weight = DetailsWeight.Remarks }],
                [new DetailsFact("Author", "Somebody"), new DetailsFact("Needs mods", "none")])
            {
                HasRestart = true,
                Description = string.Join(' ', Enumerable.Repeat("described", 60)),
            });

            canvas.All.Max(drawn => drawn.Area.Bottom).Should().BeLessThanOrEqualTo(541f, $"{sentences} sentences");
        }
    }

    /// <summary>Six ids of a common length: the player has to find every one of them.</summary>
    [Fact]
    public void AbsentMods_ShareOneSentence_ThatNamesThemAll()
    {
        foreach (Language language in ScreenHarness.Languages)
        {
            using ScreenHarness screen = Scenes.All["many-absent-mods"](language);

            screen.Picture.Details!.Boxes.Should().ContainSingle().Which.Sentences.Should().ContainSingle();
            string read = screen.Read();
            for (int i = 1; i <= 6; i++)
                read.Should().Contain("author.library.number" + i);
            Beside(screen).Should().Contain(screen.Texts[MenuText.Author], "the facts have room as well");
        }
    }

    /// <summary>First the text of others gets shorter, then the facts go, and what the menu itself says stays.</summary>
    [Fact]
    public void TheTextOfOthers_GivesWayFirst_ThenTheFacts()
    {
        using ScreenHarness brief = Open("at fault 0", Language.English, "short");
        string[] all = Beside(brief.GoTo(Subject));
        all.Should().Contain(["short", "InvalidOperationException"]).And.NotContain("Author", "a few lines are too many here");

        using ScreenHarness full = Open("at fault 0", Language.English, Scenes.LongText);
        Verbatim(full.GoTo(Subject)).Should().Be(4);
        Beside(full).Should().NotContain("Faults")
            .And.Contain([.. all.Where(text => text.EndsWith('.'))], "every sentence of the menu has stayed");

        using ScreenHarness fuller = Open("at fault 8", Language.English, Scenes.LongText);
        Verbatim(fuller.GoTo(Subject)).Should().BeLessThan(4);
        Beside(fuller).Should().NotContain("Remarks").And.Contain("Mod stopped at tick 0");

        // Here nothing but the text is long, so it alone gives way.
        using ScreenHarness simple = Scenes.All["at-fault"](Language.English);
        int texts = Beside(simple).Length;
        using ScreenHarness longer = Scenes.Open(new ScreenHarness(Scenes.WithAFault(Scenes.Game(), string.Join(' ', Enumerable.Repeat("word", 300)))));
        Verbatim(longer).Should().BeInRange(4, 7);
        Beside(longer).Should().Contain(["Faults", "Author", "For engine", "Needs mods", "Needed by"])
            .And.HaveCount(texts - Verbatim(simple) + Verbatim(longer));

        static int Verbatim(ScreenHarness screen)
            => screen.Draw().All.Count(drawn =>
                drawn.Style == MenuStyle.Verbatim && drawn.Colour == MenuStyle.Middle && drawn.Shown is { Length: > 0 });
    }

    /// <summary>
    /// What has happened to the mod is shortened after the reasons, and by whole paragraphs. The room that this leaves
    /// belongs to the reasons again.
    /// </summary>
    [Fact]
    public void AReasonIsLeftOut_OnlyWhereItHasNoRoom()
    {
        var painter = new DetailsPainter();
        int leftOutSomewhere = 0;
        for (int paragraphs = 1; paragraphs <= 6; paragraphs++)
        {
            for (int words = 5; words <= 60; words += 5)
            {
                for (int count = 2; count <= 12; count++)
                {
                    string[] reasons = [.. Enumerable.Range(1, count).Select(i => $"Reason {i}.")];
                    var canvas = new RecordingCanvas(ScreenHarness.Fonts);
                    painter.Draw(canvas, new MenuDetails("Name", "id", [Told(paragraphs, words), Reasons(reasons)], []));

                    string[] drawn = [.. canvas.All.Where(one => one.Shown is not null).Select(one => one.Shown!)];
                    int leftOut = reasons.Except(drawn).Count();
                    float free = MenuLayout.Details.Bottom - canvas.All.Max(one => one.Area.Bottom);
                    string what = $"{paragraphs} of {words} words before {count} reasons: {leftOut} are left out, {free} is free";
                    free.Should().BeGreaterThanOrEqualTo(0f, what);
                    if (leftOut == 0)
                        continue;
                    leftOutSomewhere++;
                    leftOut.Should().BeGreaterThan(1, what + ", and the count takes as much room as one of them");
                    free.Should().BeLessThan(24f, what);
                }
            }
        }
        leftOutSomewhere.Should().BeGreaterThan(20);

        static DetailsBox Told(int paragraphs, int words)
            => new(Tone.Bad, "What happened", [.. Enumerable.Range(0, paragraphs).Select(i => $"{i} " + string.Join(' ', Enumerable.Repeat("word", words)))])
            {
                Weight = DetailsWeight.News,
            };

        static DetailsBox Reasons(string[] sentences) => new(Tone.Warning, "Why not", sentences)
        {
            Weight = DetailsWeight.Reasons,
            More = [.. Enumerable.Range(1, sentences.Length).Select(i => $"and {i} more")],
        };
    }

    private static void TheRestIsCounted(ScreenHarness screen, DetailsBox reasons, string[] drawn, string what)
    {
        int shown = reasons.Sentences.Count(sentence => drawn.Contains(FirstLineOf(sentence)));
        int leftOut = reasons.Sentences.Count - shown;
        string[] counts = [.. drawn.Where(text => reasons.More.Contains(text))];
        counts.Should().Equal(leftOut == 0 ? [] : [screen.Texts.With(MenuText.AndMore, leftOut)], what);
        if (leftOut > 0)
            drawn.Should().NotContain(screen.Texts[MenuText.Author], "the facts go before a reason does");
    }

    // What a sentence begins with. Those that differ only behind it would be counted as one, so the names here differ early.
    private static string FirstLineOf(string sentence)
    {
        ReadOnlySpan<char> rest = sentence;
        return ScreenHarness.Fonts.NextLine(ref rest, MenuStyle.Sentence, 366f).ToString();
    }

    private static string[] Beside(ScreenHarness screen) =>
    [
        .. screen.Draw().All
            .Where(drawn => drawn.Shown is { Length: > 0 } && drawn.Area.Left >= MenuLayout.Details.Left
                && drawn.Area.Top > MenuLayout.Header.Bottom && drawn.Area.Top < MenuLayout.Footer.Top)
            .Select(drawn => InTheirPlace(drawn).Shown!),
    ];

    private static Drawn InTheirPlace(Drawn drawn)
    {
        drawn.Area.Bottom.Should().BeLessThanOrEqualTo(MenuLayout.Footer.Top - 6f, drawn.ToString());
        return drawn;
    }

    private static ScreenHarness Open(string world, Language language, string text = Scenes.LongText)
    {
        int number = int.TryParse(world.Split(' ')[^1], out int given) ? given : 0;
        MenuHarness mods = world.StartsWith("absent ") ? Needy(number, locked: 0, otherVersion: 0)
            : world.StartsWith("at fault ") ? AtFault(number, text)
            : Worlds[world]();
        ValidationWarning[] warnings = text != Scenes.LongText ? [] :
        [
            new(Subject, "left out") { Kind = ValidationWarningKind.TypesLeftOut },
            new(Subject, "not there") { Kind = ValidationWarningKind.OptionalDependencyAbsent, OtherModId = LongId },
            new(Subject, Scenes.LongText),
        ];
        ScreenHarness screen = Scenes.Open(new ScreenHarness(mods, language, world == "at fault 0" ? [] : warnings));
        if (world == "a refused mod is needed by a locked one")
        {
            screen.GoTo(User).Press(Key.R).Press(Key.Enter).Frame(1f).Press(Key.Enter).FinishCommit().GoTo(Subject);
            (screen.Selected.IsRefused, screen.Selected.Mod!.Fault is not null, screen.Selected.Mod.CanToggle)
                .Should().Be((true, true, false), "this world is about all three at once");
        }
        return screen;
    }

    private static MenuHarness BrokenFolders()
    {
        MenuHarness mods = Scenes.Game();
        mods.PutUnreadable(Path.Combine("games", "mods", LongName), string.Join(' ', Enumerable.Repeat(Scenes.LongText, 4)));
        mods.PutRepeated(LongId, [.. Enumerable.Range(0, 30).Select(i => Path.Combine("games", "mods", $"{LongId} ({i})"))]);
        return mods;
    }

    private static MenuHarness Needy(int absent, int locked, int otherVersion)
    {
        MenuHarness mods = Scenes.Game();
        var needs = new List<ModDependency>();
        for (int i = 0; i < absent; i++)
            needs.Add(ModDependency.Required($"tests.absent{i}.{LongId}"));
        for (int i = 0; i < locked; i++)
        {
            string id = $"tests.locked{i}";
            mods.PutManifest(Scenes.Manifest(id, $"Locked{i} {LongName}", needs: ModDependency.Required("tests.nowhere")));
            needs.Add(ModDependency.Required(id));
        }
        for (int i = 0; i < otherVersion; i++)
        {
            string id = $"tests.old{i}";
            mods.PutManifest(Scenes.Manifest(id, $"Old{i} {LongName}"));
            needs.Add(ModDependency.Required(id, VersionConstraint.Parse("^10.20.30")));
        }
        mods.PutManifest(Scenes.Manifest(Subject, LongName, author: LongName, needs: [.. needs]));
        return mods;
    }

    private static MenuHarness AtFault(int dependents, string text)
    {
        MenuHarness mods = Scenes.Game();
        mods.Start(
        [
            Scenes.Manifest(Subject, "Beds and Chairs", hotReload: false, author: LongName),
            .. Enumerable.Range(0, dependents).Select(i => Scenes.Manifest(
                $"tests.user{i}", $"User{i} {LongName}", hotReload: i % 2 == 0, needs: ModDependency.Required(Subject))),
        ]);
        Break(mods, text);
        return mods;
    }

    // It broke, was to come back for a mod that the player restarts, and could not be loaded: a refusal, the fault
    // before it, and a reason, because the other mod is a part of the game and is never taken out. The disk of the test
    // holds its code for one load.
    private static MenuHarness NeededByALockedOne()
    {
        var mods = new MenuHarness(User);
        mods.Start(
            Scenes.Manifest(Subject, LongName, author: LongName),
            Scenes.Manifest(User, $"User {LongName}", needs: ModDependency.Required(Subject)));
        Break(mods, Scenes.LongText);
        return mods;
    }

    private static void Break(MenuHarness mods, string text) => mods.Engine.Faults.ReportFault(new ModFaultReport(
        Subject, "Some.Beds.ASystemWithAnUnusuallyLongNameThatHardlyFitsInOneLine", ModActivity.EventHandler,
        "Some.Events.AnEventWithAnUnusuallyLongName", "System.InvalidOperationException", text));
}
