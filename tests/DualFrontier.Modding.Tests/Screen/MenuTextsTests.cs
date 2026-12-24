using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using DualFrontier.Launcher.ModMenu;
using DualFrontier.Runtime.Ui;
using Xunit;

namespace DualFrontier.Modding.Tests.Screen;

/// <summary>The two tables of texts: they say the same things, and each text can be drawn where it belongs.</summary>
public sealed class MenuTextsTests
{
    // The names that are filled in: ids and names of this length are common, and longer ones are cut by themselves.
    private const string Name = "Weather Contracts";

    private static readonly IReadOnlyDictionary<MenuText, string>[] Tables = [EnglishTexts.Table, RussianTexts.Table];

    [Fact]
    public void EveryTextIsThere_InBothLanguages()
    {
        foreach (IReadOnlyDictionary<MenuText, string> table in Tables)
        {
            table.Keys.Should().BeEquivalentTo(Enum.GetValues<MenuText>());
            table.Values.Should().OnlyContain(text => text.Trim() == text && text.Length > 0 && !text.Contains('!'));
        }
    }

    [Fact]
    public void ATextHasTheSamePlacesInBothLanguages_AndInEachOfItsForms()
    {
        foreach (MenuText text in Enum.GetValues<MenuText>())
        {
            string[] english = EnglishTexts.Table[text].Split(MenuTexts.FormSeparator);
            string[] russian = RussianTexts.Table[text].Split(MenuTexts.FormSeparator);

            (english.Length, russian.Length).Should().BeOneOf([(1, 1), (2, 3)], $"{text} has forms in both or in none");
            // The number itself may be missing: the names behind it say how many there are.
            english.Concat(russian).Select(form => string.Concat(Places(form).Where(place => english.Length == 1 || place != '0')))
                .Distinct().Should().ContainSingle($"{text} is filled in alike");
        }

        static IEnumerable<char> Places(string form)
            => Regex.Matches(form, @"\{(\d)\}").Select(place => place.Groups[1].Value[0]).Distinct().Order();
    }

    [Theory]
    [InlineData(0, "Найдено 0 модов", "0 mods found")]
    [InlineData(1, "Найден 1 мод", "1 mod found")]
    [InlineData(2, "Найдено 2 мода", "2 mods found")]
    [InlineData(4, "Найдено 4 мода", "4 mods found")]
    [InlineData(5, "Найдено 5 модов", "5 mods found")]
    [InlineData(11, "Найдено 11 модов", "11 mods found")]
    [InlineData(12, "Найдено 12 модов", "12 mods found")]
    [InlineData(21, "Найден 21 мод", "21 mods found")]
    [InlineData(22, "Найдено 22 мода", "22 mods found")]
    [InlineData(25, "Найдено 25 модов", "25 mods found")]
    [InlineData(111, "Найдено 111 модов", "111 mods found")]
    [InlineData(1001, "Найден 1001 мод", "1001 mods found")]
    public void ANumberChoosesTheForm(int number, string russian, string english)
    {
        MenuTexts.In(Language.Russian).Counted(MenuText.Found, number).Should().Be(russian);
        MenuTexts.In(Language.English).Counted(MenuText.Found, number).Should().Be(english);
    }

    [Fact]
    public void NamesStandInOneSentence()
    {
        MenuTexts texts = MenuTexts.In(Language.Russian);

        texts.List([]).Should().Be("нет");
        texts.List(["A"]).Should().Be("A");
        texts.List(["A", "B"]).Should().Be("A и B");
        texts.List(["A", "B", "C"]).Should().Be("A, B и C");
    }

    /// <summary>A name comes from a mod and can hold what a text to be filled in means something by.</summary>
    [Fact]
    public void ANameWithBraces_IsAName()
        => MenuTexts.In(Language.English).Counted(MenuText.On, 1, "{0} {").Should().Be("Will turn on: {0} {");

    /// <summary>
    /// Each text in the style and the width it is drawn with, in both languages and all forms. That the places here are
    /// those of the painter shows in <see cref="ScenesTests.NoTextOfTheEngineIsCut"/>.
    /// </summary>
    [Fact]
    public void EveryTextFitsItsPlace_AndEveryCharacterIsInTheAtlas()
    {
        Dictionary<MenuText, Place> places = PlacesOfTheTexts();
        places.Keys.Should().BeEquivalentTo(Enum.GetValues<MenuText>(), "a new text needs its place here");
        var wrong = new List<string>();
        foreach (IReadOnlyDictionary<MenuText, string> table in Tables)
        {
            foreach ((MenuText key, Place place) in places)
            {
                foreach (string form in table[key].Split(MenuTexts.FormSeparator))
                {
                    string text = string.Format(CultureInfo.InvariantCulture, form, [.. place.Values]);
                    if (text.Any(character => !ScreenHarness.Fonts.Has(character, place.Style.Font)))
                        wrong.Add($"{key}: a character of '{text}' is not in the atlas");
                    if (LinesOf(text, place) > place.Lines)
                        wrong.Add($"{key}: '{text}' needs more than {place.Lines} line(s) of {place.Width}");
                }
            }
        }
        wrong.Should().BeEmpty();
    }

    /// <summary>All four parts of the plan at once, with two digits each, and what stands above it after a refusal.</summary>
    [Fact]
    public void ThePlanInNumbers_FitsTheFooter()
    {
        foreach (Language language in ScreenHarness.Languages)
        {
            MenuTexts texts = MenuTexts.In(language);
            float width = 3f * 18f;
            foreach (MenuText text in new[] { MenuText.OnCount, MenuText.OffCount, MenuText.OffBrokenCount, MenuText.ReloadCount })
                width += ScreenHarness.Fonts.Measure(texts.Counted(text, 55), MenuStyle.Footer);

            width.Should().BeLessThan(MenuLayout.FooterTextWidth);
            (ScreenHarness.Fonts.Measure(texts[MenuText.RefusedInPart], MenuStyle.Footer) + 18f
                + ScreenHarness.Fonts.Measure(texts.Counted(MenuText.AlreadyOffCount, 55), MenuStyle.Footer))
                .Should().BeLessThan(MenuLayout.FooterTextWidth);
        }
    }

    [Theory]
    [InlineData(null, "ru-RU", "Russian")]
    [InlineData(null, "uk-UA", "Russian")]
    [InlineData(null, "be-BY", "Russian")]
    [InlineData(null, "en-US", "English")]
    [InlineData(null, "de-DE", "English")]
    [InlineData(null, "", "English")]
    [InlineData("ru", "en-US", "Russian")]
    [InlineData("EN", "ru-RU", "English")]
    [InlineData("klingon", "ru-RU", "Russian")]
    [InlineData("", "ru-RU", "Russian")]
    public void TheLanguage_IsTheNamedOne_OrThatOfTheSystem(string? named, string system, string expected)
        => Launcher.ModMenu.Languages.Choose(named, CultureInfo.GetCultureInfo(system)).ToString().Should().Be(expected);

    /// <summary>What the key R answers with, and what stands in the way of a chosen load, stand in one line of the footer.</summary>
    [Fact]
    public void AReasonThatTheFooterGives_FitsIt()
    {
        foreach (Language language in ScreenHarness.Languages)
        {
            MenuTexts texts = MenuTexts.In(language);
            foreach (MenuText text in new[]
            {
                MenuText.ReloadNotWhileRunning, MenuText.StartAnew, MenuText.LeavesAtFault, MenuText.NeededByLockedForRestart,
                MenuText.NeededByChosenForNewVersion, MenuText.NeededByChosenAsItIs, MenuText.NeededByOneThatCannotCome,
                MenuText.NeedsAbsentMod, MenuText.NeedsAbsentMods, MenuText.NeedsLockedMod, MenuText.NeedsModThatIsOff, MenuText.NeedsOtherVersion,
                MenuText.ForOtherEngine, MenuText.IsOtherVersion, MenuText.IsInACircle, MenuText.ChangesTheSame, MenuText.AsksTooMuch,
                MenuText.LibraryThatRuns, MenuText.IsRepeated, MenuText.IsGone, MenuText.OnAfterRestart, MenuText.BackAfterRestart,
                MenuText.IdIsLoadedAlready, MenuText.NewVersionDoesNotFit, MenuText.NeededByMarkedRoot,
            })
            {
                Width(texts.With(text, Name, "10.20.30 or newer (10.x)", "10.20.30"))
                    .Should().BeLessThanOrEqualTo(MenuLayout.FooterTextWidth, $"{language} {text}");
            }

            // When no row can hold the reason of a refusal, the footer names the mod before it.
            foreach (MenuText text in new[]
            {
                MenuText.NeedsAbsentMod, MenuText.NeedsModThatIsOff, MenuText.RefusedNeedsModNowOn, MenuText.RefusedNeedsModThatStays, MenuText.RefusedFile,
            })
                Width($"{Name}. {texts.With(text, Name)}").Should().BeLessThanOrEqualTo(MenuLayout.FooterTextWidth, $"{language} {text}");
        }
    }

    private static float Width(string text) => ScreenHarness.Fonts.Measure(text, MenuStyle.FooterSecond);

    private static int LinesOf(string text, Place place) => place.Lines == 1
        ? ScreenHarness.Fonts.Measure(text, place.Style) <= place.Width ? 1 : 2
        : ScreenHarness.Fonts.CountLines(text, place.Style, place.Width);

    private static Dictionary<MenuText, Place> PlacesOfTheTexts()
    {
        const float Box = 366f;
        const float Fact = 284f;
        const float FactLabel = 104f;
        const float Card = 340f;
        const float Message = 620f;
        float footer = MenuLayout.FooterTextWidth;
        var places = new Dictionary<MenuText, Place>();

        Add(MenuStyle.Title, 200f, 1, [], MenuText.Title);
        Add(MenuStyle.Summary, 200f, 1, [99], MenuText.Found, MenuText.Running, MenuText.Broken, MenuText.Unusable);
        Add(MenuStyle.Pill, 160f, 1, [], MenuText.GamePaused);
        Add(MenuStyle.DetailsId, 400f, 1, [9_999_999_999], MenuText.Tick);
        Add(MenuStyle.Summary, 400f, 1, [], MenuText.BackToGame, MenuText.PleaseWait, MenuText.KeyKeep);
        Add(MenuStyle.HintKey, 60f, 1, [], MenuText.KeySpace);
        Add(MenuStyle.Hint, 200f, 1, [], MenuText.KeyChoose, MenuText.KeySwitch, MenuText.KeyApply, MenuText.KeyTab, MenuText.KeyClose,
            MenuText.KeyTurnOffTogether, MenuText.KeyReload);
        Add(MenuStyle.Column, MenuLayout.VersionWidth, 1, [], MenuText.ColumnMod, MenuText.ColumnVersion);
        Add(MenuStyle.Column, MenuLayout.StateWidth, 1, [], MenuText.ColumnState);
        Add(MenuStyle.Group, MenuLayout.NameWidth, 1, [], MenuText.PartsOfTheGame);
        Add(MenuStyle.RowState, MenuLayout.StateWidth, 1, [],
            MenuText.StateRunning, MenuText.StateOff, MenuText.StateBroken, MenuText.StateRefused, MenuText.StateUnreadable,
            MenuText.StateRepeated);
        // Two thirds of the row stay for the name.
        Add(MenuStyle.Tag, MenuLayout.NameWidth / 3f - 24f, 1, [], MenuText.WillTurnOn, MenuText.WillTurnOff, MenuText.WillReload,
            MenuText.NewOnDisk);
        Add(MenuStyle.MessageTitle, Message, 1, [], MenuText.Waiting, MenuText.NoMods, MenuText.DiskFailure);
        Add(MenuStyle.Sentence, Message, 4, [], MenuText.NoModsAdvice, MenuText.DiskFailureAdvice);
        // With a margin to the cut corners.
        Add(MenuStyle.Button, MenuLayout.Secondary.Width - 24f, 1, [], MenuText.Cancel, MenuText.Close, MenuText.Keep);
        Add(MenuStyle.Button, MenuLayout.Primary.Width - 24f, 1, [], MenuText.Apply, MenuText.TurnOffTogether, MenuText.TryAgain);
        // Behind the key, with a margin to the cut corner.
        Add(MenuStyle.Button, MenuLayout.Restart.Width - 36f - 8f, 1, [], MenuText.ReloadButton, MenuText.ReloadButtonUndo);
        Add(MenuStyle.Footer, footer, 1, [2, Name, $"{Name}, {Name}"],
            MenuText.NothingChanges, MenuText.On, MenuText.Off, MenuText.OffBroken, MenuText.Reload, MenuText.OnCount, MenuText.OffCount,
            MenuText.OffBrokenCount, MenuText.ReloadCount, MenuText.OthersNeedIt, MenuText.OthersNeedItCount, MenuText.ReloadTogether, MenuText.OnTogether,
            MenuText.OnForTheChange,
            MenuText.NothingChanged, MenuText.ModsAsBefore, MenuText.RefusedInPart, MenuText.AlreadyOff, MenuText.AlreadyOffCount, MenuText.OldVersionRunsOn);
        Add(MenuStyle.FooterSecond, footer, 1, [2, Name, $"{Name}, {Name}"],
            MenuText.HowToAdd, MenuText.SeeTheReason, MenuText.TurnOffAll, MenuText.RefusedAdvice, MenuText.DoneOf,
            MenuText.ReloadKeepsWorld, MenuText.RestartRefusedAdvice, MenuText.RestartRefusedLockedAdvice, MenuText.WorldWasWritten,
            MenuText.WorldWasWrittenByNewMod, MenuText.WorldWasWrittenByNewCode);
        // It stands in the footer too, which is wider.
        Add(MenuStyle.FooterSecond, Card, 1, [], MenuText.ChoiceLasts);
        Add(MenuStyle.Footer, footer, 1, [Name],
            MenuText.StepUnloading, MenuText.StepMemory, MenuText.StepLoading, MenuText.StepChecking, MenuText.StepStarting,
            MenuText.StepScheduling, MenuText.StepSeeding);
        Add(MenuStyle.Fact, FactLabel, 1, [],
            MenuText.Author, MenuText.ForEngine, MenuText.Needs, MenuText.NeededBy, MenuText.Kind, MenuText.Faults, MenuText.Folder,
            MenuText.Folders);
        Add(MenuStyle.Fact, Fact, 2, [123_456, 9_999_999_999], MenuText.FaultsLast);
        Add(MenuStyle.Fact, Fact, 2, [Name, Name],
            MenuText.AuthorUnknown, MenuText.None, MenuText.Absent, MenuText.Optional, MenuText.Library, MenuText.Or, MenuText.And);
        Add(MenuStyle.Sentence, Box, 4, [Name, "10.20.30 or newer (10.x)"],
            MenuText.ForOtherEngine, MenuText.IsOtherVersion, MenuText.IsInACircle, MenuText.ChangesTheSame, MenuText.AsksTooMuch,
            MenuText.LibraryThatRuns);
        Add(MenuStyle.BoxTitle, Box, 1, [9_999_999_999],
            MenuText.WhyNotOn, MenuText.WhyNotOff, MenuText.StoppedAt, MenuText.WasStoppedAt, MenuText.NotTurnedOn, MenuText.RestartRefused, MenuText.Notes,
            MenuText.CannotBeRead, MenuText.SeveralTimes);
        Add(MenuStyle.Sentence, Box, 4, [Name, "10.20.30 or newer (10.x)", "10.20.30"],
            MenuText.PartOfTheGame, MenuText.SharedBase, MenuText.NeedsRestart, MenuText.BackAfterRestart, MenuText.LeavesAtFault,
            MenuText.NeedsAbsentMod, MenuText.NeedsLockedMod, MenuText.NeedsOtherVersion, MenuText.NeededByLocked,
            MenuText.NeededByLockedForRestart, MenuText.NeededByChosenForNewVersion, MenuText.NeededByChosenAsItIs,
            MenuText.NeededByOneThatCannotCome, MenuText.NeedsModThatIsOff, MenuText.RefusedNeedsModNowOn, MenuText.IsRepeated,
            MenuText.NewVersionDoesNotFit, MenuText.NeededByMarkedRoot, MenuText.RefusedNeedsModThatStays, MenuText.IdIsLoadedAlready,
            MenuText.IsGone, MenuText.BrokeInUpdate, MenuText.BrokeInHandler, MenuText.BrokeElsewhere, MenuText.BrokeOutside,
            MenuText.GoesOnWithout, MenuText.OthersMayFail, MenuText.StartAnew, MenuText.RefusedVersion, MenuText.RefusedFile,
            MenuText.RefusedThrew, MenuText.RefusedConflict, MenuText.RefusedConflictWithGame, MenuText.RefusedCycle, MenuText.RefusedData,
            MenuText.RefusedMod, MenuText.NoteOptional, MenuText.NoteTypes, MenuText.NoteUnload, MenuText.NoteMemory,
            MenuText.CannotBeReadAdvice, MenuText.SeveralTimesAdvice, MenuText.OnAfterRestart, MenuText.NeedsAbsentMods,
            MenuText.RefusedForAnother);
        // In the details and, without it, as a line of the footer.
        Add(MenuStyle.Sentence, Box, 4, [], MenuText.NewOnDiskAdvice, MenuText.NewOnDiskShared, MenuText.ReloadNotWhileRunning);
        Add(MenuStyle.Sentence, Box, 1, [55], MenuText.AndMore);
        Add(MenuStyle.Sentence, Card, 3, [2, $"{Name}, {Name}"],
            MenuText.DoneOn, MenuText.DoneOff, MenuText.DoneOffBroken, MenuText.DoneReload);
        Add(MenuStyle.Sentence, 180f, 1, [55], MenuText.HasStopped, MenuText.ModsHaveStopped);
        Add(MenuStyle.Hint, 60f, 1, [], MenuText.ShowsWhy);
        return places;

        void Add(UiTextStyle style, float width, int lines, object[] values, params MenuText[] texts)
        {
            foreach (MenuText text in texts)
                places.Add(text, new Place(style, width, lines, values));
        }
    }

    private sealed record Place(UiTextStyle Style, float Width, int Lines, IReadOnlyList<object> Values);
}
