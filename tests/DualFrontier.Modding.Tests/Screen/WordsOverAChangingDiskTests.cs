using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Launcher.ModMenu;
using DualFrontier.Modding.Tests.Menu;
using DualFrontier.Runtime.Input;
using Xunit;

namespace DualFrontier.Modding.Tests.Screen;

/// <summary>
/// What the menu says when a new version cannot come in, or comes while the menu is open: each sentence is true, stands
/// at the mod it is about, and advises what can be done.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class WordsOverAChangingDiskTests
{
    private const string One = "tests.words.one";
    private const string Two = "tests.words.two";
    private const string Library = "tests.words.library";
    private const string Other = "tests.words.other";
    private const string Absent = "tests.words.absent";
    private static readonly MenuTexts English = MenuTexts.In(Language.English);
    private static readonly VersionConstraint Second = VersionConstraint.Parse("^2.0.0");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AQuestionAboutARestart_EndsWhenItsAnswerIsAnother(bool itCannotBeDone)
    {
        using ScreenHarness screen = Over(out DiskMenu disk, [Manifest(One), Manifest(Two, needs: ModDependency.Required(One))]);
        disk.Put(Manifest(Library));
        screen.Press(Key.Escape).Press(Key.F10).Frame().GoTo(One).Press(Key.R);
        screen.Picture.Phase.Should().Be(MenuPhase.Asking);

        disk.Put(Manifest(One, "2.0.0", needs: ModDependency.Required(itCannotBeDone ? Absent : Library)));
        disk.Rounds(2);
        screen.Frame();

        screen.Picture.Phase.Should().Be(MenuPhase.Choosing);
        screen.Picture.Focus.Should().Be(MenuFocus.List);
        screen.Picture.PrimaryLabel.Should().Be("Apply");
        screen.Picture.Plan.Should().BeEmpty();
        screen.Selected.Key.Should().Be(One);
        Remarks(screen).Should().Equal(itCannotBeDone
            ? "It needs the mod tests.words.absent, which is not there. Put it into the folder mods and open this window again."
            : "A newer version of this mod is on the disk. Press R and then Apply to take it.");
        screen.Frame(1f).Press(Key.R).Picture.Phase.Should().Be(itCannotBeDone ? MenuPhase.Choosing : MenuPhase.Asking);
    }

    [Fact]
    public void AQuestion_StaysWhenSomethingElseHasChanged()
    {
        using ScreenHarness screen = Over(
            out DiskMenu disk, [Manifest(One), Manifest(Two, needs: ModDependency.Required(One)), Manifest(Other)]);
        screen.GoTo(One).Press(Key.R);

        disk.Put(Manifest(Other, "2.0.0"));
        disk.Rounds(2);
        screen.Frame();

        screen.Picture.List.Items[screen.Picture.List.IndexOf(Other)].Tag.Should().Be("new version");
        screen.Picture.Phase.Should().Be(MenuPhase.Asking);
        screen.Press(Key.Enter).Picture.Plan.Should().ContainSingle().Which.Text.Should().Contain("Will restart");
    }

    /// <summary>The mod that was asked about does not run, so nothing of it is left when its folder goes.</summary>
    [Fact]
    public void AQuestionAboutAModThatIsGone_Ends()
    {
        using ScreenHarness screen = Over(
            out DiskMenu disk, [Manifest(One)], [Manifest(Library), Manifest(Two, needs: ModDependency.Required(Library))]);
        screen.GoTo(Two).Press(Key.Space).GoTo(Library).Press(Key.Space);
        screen.Picture.Phase.Should().Be(MenuPhase.Asking);

        disk.Delete(Library);
        disk.Put(Manifest(One, "2.0.0"));
        disk.Rounds(2);
        screen.Frame();

        screen.Picture.Phase.Should().Be(MenuPhase.Choosing);
        screen.Picture.List.IndexOf(Library).Should().Be(-1);
        screen.GoTo(Two);
        screen.Picture.FooterSecond.Should().Be(
            "It needs the mod tests.words.library, which is not there. Put it into the folder mods and open this window again.");
    }

    [Theory]
    [InlineData("en", "Sleepers uses Beds, so it restarts too.", "Wood turns on too, because this change needs it.", "Restart: 2 mods",
        "On: 1 mod")]
    [InlineData(
        "ru", "Sleepers использует Beds и тоже перезапустится.", "Wood тоже включится: без него это изменение невозможно.",
        "Перезапустить: 2 мода", "Включить: 1 мод")]
    public void TheQuestionOfARestart_SaysWhoRestartsAndWhoTurnsOn(
        string language, string restarts, string turnsOn, string restartsShort, string turnsOnShort)
    {
        using ScreenHarness screen = Scenes.All["question-about-restart-that-turns-on"](Of(language));

        screen.Picture.Phase.Should().Be(MenuPhase.Asking);
        screen.Picture.Plan.Select(clause => (clause.Text, clause.Short))
            .Should().Equal((restarts, restartsShort), (turnsOn, turnsOnShort));
        screen.Press(Key.Enter).Picture.Plan.Should().HaveCount(2);
        screen.Picture.List.Items.Should().OnlyContain(row => row.Mod!.IsPendingActive);
    }

    [Fact]
    public void ARestartThatOnlyTurnsOnAnother_DoesNotSayThatThatOneRestarts()
    {
        using ScreenHarness screen = Over(out DiskMenu disk, [Manifest(One)], [Manifest(Two)]);
        disk.Put(Manifest(One, "2.0.0", needs: ModDependency.Required(Two)));
        disk.Rounds(2);
        screen.Frame().GoTo(One).Press(Key.R);

        screen.Picture.Phase.Should().Be(MenuPhase.Asking);
        screen.Picture.Plan.Should().ContainSingle().Which.Text
            .Should().Be("tests.words.one needs tests.words.two, so it turns on too.");
    }

    [Theory]
    [InlineData("en", "It needs the mod tests.wood, which is not there. Put it into the folder mods and open this window again.")]
    [InlineData("ru", "Ему нужен мод tests.wood, а его нет. Положите его в папку mods и откройте это окно снова.")]
    public void AMarkThatTheDiskForbidsSince_StaysAndSaysWhy(string language, string why)
    {
        using ScreenHarness screen = Scenes.All["chosen-and-forbidden-since"](Of(language));

        screen.Selected.Mod!.Change.Should().Be(ModChange.Reload);
        screen.Picture.FooterSecond.Should().Be(why);
        screen.Picture.PrimaryWorks.Should().BeTrue("the commit refuses and says why");
        Remarks(screen).Should().Equal(why);
        screen.Draw().Texts.Should().Contain(why);
    }

    /// <summary>What the last key had to say was said before the disk changed.</summary>
    [Fact]
    public void WhatStandsInTheWay_GoesBeforeAnOlderRemark()
    {
        using ScreenHarness screen = Over(
            out DiskMenu disk, [Manifest(One)], [Manifest(Library), Manifest(Two, needs: ModDependency.Required(Library))]);
        screen.GoTo(Two).Press(Key.Space).Picture.FooterSecond.Should().Be(
            "tests.words.two needs tests.words.library, so it turns on too.");

        disk.Put(Manifest(Two, "2.0.0", needs: ModDependency.Required(Absent)));
        disk.Put(Manifest(One, "2.0.0"));
        disk.Rounds(2);
        screen.Frame();

        screen.Picture.FooterSecond.Should().StartWith("It needs the mod tests.words.absent, which is not there.");
        screen.GoTo(One).Picture.FooterSecond.Should().BeNull("nothing is wrong with this one");
    }

    /// <summary>The key was pressed with the obstacle in sight, so its answer is the news.</summary>
    [Fact]
    public void WhatStandsInTheWay_GivesWayToTheAnswerOfAKey()
    {
        using ScreenHarness screen = Over(
            out DiskMenu disk, [Manifest(One)], [Manifest(Other, needs: ModDependency.Required(One, Second))]);
        disk.Put(Manifest(One, "2.0.0"));
        disk.Rounds(2);
        screen.Frame().GoTo(One).Press(Key.R).GoTo(Other).Press(Key.Space).GoTo(One);
        disk.Put(Manifest(One, "2.1.0", needs: ModDependency.Required(Absent)));
        disk.Rounds(2);
        screen.Frame().Picture.FooterSecond.Should().StartWith("It needs the mod tests.words.absent, which is not there.");

        screen.Press(Key.R).Picture.FooterSecond.Should().StartWith("The mod tests.words.other needs this one in version 2.x.");

        screen.GoTo(Other).GoTo(One).Picture.FooterSecond.Should().StartWith("It needs the mod tests.words.absent");
    }

    [Fact]
    public void AModThatThePlayerTookOutAndThatIsNeededNow_IsSaidToBeSwitchedOff()
    {
        using ScreenHarness screen = Over(out DiskMenu disk, [Manifest(One), Manifest(Two)]);
        screen.GoTo(Two).Press(Key.Space).GoTo(One).Press(Key.R);

        disk.Put(Manifest(One, "2.0.0", needs: ModDependency.Required(Two)));
        disk.Rounds(2);
        screen.Frame();

        screen.Picture.FooterSecond.Should().Be("It needs the mod tests.words.two, which is switched off in the list. Switch it on.");
        screen.Picture.List.Items[screen.Picture.List.IndexOf(Two)].Tag.Should().Be("will turn off");
        screen.GoTo(Two).Press(Key.Space).GoTo(One).Picture.FooterSecond.Should().Be(English[MenuText.ReloadKeepsWorld]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ANewVersionThatCannotCome_SaysWhy_AndNotThatItWaitsForANewStart(bool itIsForAnotherEngine)
    {
        using ScreenHarness screen = Over(out DiskMenu disk, [Manifest(One)]);
        disk.Put(itIsForAnotherEngine
            ? new ModManifest { Id = One, Name = One, Version = "2.0.0", ApiVersion = VersionConstraint.Parse("^99.0.0") }
            : Manifest(One, "2.0.0", needs: ModDependency.Required(Absent)));
        disk.Rounds(2);
        screen.Frame().GoTo(One);

        Remarks(screen).Should().Equal(itIsForAnotherEngine
            ? English[MenuText.ForOtherEngine]
            : English.With(MenuText.NeedsAbsentMod, Absent));
    }

    [Theory]
    [InlineData("en", "The mod tests.words.other is chosen with it and needs the new version. Take tests.words.other out first.")]
    [InlineData("ru", "С ним выбран мод tests.words.other, которому нужна новая версия. Сначала уберите мод tests.words.other.")]
    public void AMarkThatAChosenModCountsOn_NamesThatMod(string language, string why)
    {
        var mods = new MenuHarness();
        mods.Start(
            Manifest(Library), Manifest(One, needs: ModDependency.Optional(Library)), Manifest(Two, needs: ModDependency.Optional(Library)));
        mods.PutManifest(Manifest(Two, "2.0.0", needs: ModDependency.Optional(Library)));
        mods.Put(Manifest(Other, needs: ModDependency.Required(Two, Second)));
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(mods, Of(language)));
        screen.GoTo(Library).Press(Key.R).Press(Key.Enter).Frame(1f).GoTo(Other).Press(Key.Space);

        screen.GoTo(One).Press(Key.R);

        screen.Selected.Mod!.Change.Should().Be(ModChange.Reload);
        screen.Picture.FooterSecond.Should().Be(why);

        // What it advises helps.
        screen.GoTo(Other).Press(Key.Space).GoTo(One).Press(Key.R).Selected.Mod!.Change.Should().Be(ModChange.None);
    }

    /// <summary>The other one is content with the version that runs, and the new one gives less.</summary>
    [Theory]
    [InlineData(
        "en", "The mod tests.words.other is chosen too, and this change takes from it what it needs. Take tests.words.other out first.")]
    [InlineData(
        "ru",
        "Выбран и мод tests.words.other, а это изменение отнимет у него то, что ему нужно. Сначала уберите мод tests.words.other.")]
    public void ARestartThatWouldTakeSomethingFromAChosenMod_NamesThatMod(string language, string why)
    {
        const string Token = "kernel.publish:Some.Event";
        ModManifest Giving(string version, params string[] provided) => new()
        {
            Id = One, Name = One, Version = version, HotReload = true, Capabilities = ManifestCapabilities.Parse([], provided),
        };
        var mods = new MenuHarness();
        mods.Start(Giving("1.0.0", Token));
        mods.PutManifest(Giving("2.0.0"));
        mods.Put(new ModManifest
        {
            Id = Other, Name = Other, Version = "1.0.0", Dependencies = [ModDependency.Required(One)],
            Capabilities = ManifestCapabilities.Parse([Token], []),
        });
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(mods, Of(language)));
        screen.GoTo(Other).Press(Key.Space);

        screen.GoTo(One).Press(Key.R).Picture.FooterSecond.Should().Be(why);
    }

    [Theory]
    [InlineData(
        "en",
        "The mod tests.words.one would restart with it, and its new version cannot come in. The reason stands at tests.words.one.",
        "It needs the mod tests.words.absent, which is not there. Put it into the folder mods and open this window again.")]
    [InlineData(
        "ru",
        "Вместе с ним перезапустится мод tests.words.one, а его новая версия не может загрузиться. Причина указана у того мода.",
        "Ему нужен мод tests.words.absent, а его нет. Положите его в папку mods и откройте это окно снова.")]
    public void AHolderWhoseNewVersionCannotCome_IsTheReason_AndSaysItsOwn(string language, string why, string reason)
    {
        using ScreenHarness screen = Over(
            out DiskMenu disk, [Manifest(One, needs: ModDependency.Optional(Library)), Manifest(Two)], [Manifest(Library)], Of(language));
        disk.Put(Manifest(One, "2.0.0", needs: [ModDependency.Optional(Library), ModDependency.Required(Absent)]));
        disk.Rounds(2);
        screen.Frame().GoTo(Library);

        screen.Picture.Details!.Boxes.Should().ContainSingle(box => box.Weight == DetailsWeight.Reasons)
            .Which.Sentences.Should().Equal(why);
        screen.GoTo(One);
        Remarks(screen).Should().Equal(reason);
    }

    /// <summary>Without a manifest it is no newer version, but another row sends the player here.</summary>
    [Fact]
    public void AHolderThatIsGoneFromTheDisk_SaysSoWhereItIsTheReason()
    {
        using ScreenHarness screen = Over(
            out DiskMenu disk, [Manifest(One, needs: ModDependency.Optional(Library)), Manifest(Two)], [Manifest(Library)]);
        disk.Delete(One);
        screen.Press(Key.Escape).Press(Key.F10).Frame().GoTo(One);

        screen.Selected.Mod!.NewVersionOnDisk.Should().BeFalse();
        Remarks(screen).Should().Equal(English[MenuText.IsGone]);

        disk.Delete(Library);
        screen.Press(Key.Escape).Press(Key.F10).Frame().GoTo(One);
        screen.Picture.Details!.Boxes.Should().BeEmpty("nobody asks for it");
    }

    /// <summary>The restart of the one lost its mark by the refusal. The other one can be applied as it is.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARestartThatItsManifestRefuses_DoesNotBlameTheOthers(bool itIsSeenBefore)
    {
        using ScreenHarness screen = Over(out DiskMenu disk, [Manifest(One)], [Manifest(Two)]);
        screen.GoTo(One).Press(Key.R).GoTo(Two).Press(Key.Space);
        disk.Put(Manifest(One, "2.0.0", needs: ModDependency.Required(Absent)));
        if (itIsSeenBefore)
            disk.Rounds(2);

        screen.Frame().Press(Key.Enter).FinishCommit();

        screen.Screen.IsOpen.Should().BeTrue();
        screen.Picture.List.Items.Should().OnlyContain(row => !row.IsRefused);
        screen.Picture.FooterSecond.Should().Be(
            "tests.words.one. It needs the mod tests.words.absent, which is not there. Put it into the folder mods and open this window again.");
        screen.Press(Key.Enter).FinishCommit().Screen.IsOpen.Should().BeFalse();
        disk.Engine.ActiveIds().Should().BeEquivalentTo(One, Two);
    }

    /// <summary>The library was to come too, and its folder went away behind the choice.</summary>
    [Fact]
    public void AModThatIsGone_IsNotBlamedOnARestartThatDoesNotNeedIt()
    {
        using ScreenHarness screen = Over(out DiskMenu disk, [Manifest(One)], [Manifest(Library)]);
        screen.GoTo(One).Press(Key.R).GoTo(Library).Press(Key.Space);
        disk.Delete(Library);

        screen.Press(Key.Enter).FinishCommit();

        screen.Picture.List.Items.Should().ContainSingle().Which.IsRefused.Should().BeFalse();
        screen.Picture.FooterSecond.Should().StartWith("tests.words.library. ");
    }

    [Theory]
    [InlineData("en", "Mend the mod and apply again.")]
    [InlineData("ru", "Исправьте мод и примените снова.")]
    public void ARefusedRestartThatAChosenModCountsOn_IsNotAdvisedToBeTakenBack(string language, string advice)
    {
        using ScreenHarness screen = Over(
            out DiskMenu disk, [Manifest(One)], [Manifest(Other, needs: ModDependency.Required(One, Second))], Of(language));
        disk.Put(Manifest(One, "2.0.0"));
        disk.PutCode(One, ModKind.Regular, isBroken: true);
        screen.Press(Key.Escape).Press(Key.F10).Frame();

        screen.GoTo(One).Press(Key.R).GoTo(Other).Press(Key.Space).Press(Key.Enter).FinishCommit();

        screen.Selected.Key.Should().Be(One);
        screen.Selected.IsRefusedRestart.Should().BeTrue();
        screen.Picture.FooterSecond.Should().Be(advice);
        screen.Press(Key.R).Selected.Mod!.Change.Should().Be(ModChange.Reload, "the other one needs the new version");
    }

    [Fact]
    public void AModAtFaultThatWasToComeBack_IsNotSaidToRunOn()
    {
        using ScreenHarness screen = Over(out DiskMenu disk, [Manifest(One)]);
        disk.Fault(One);
        screen.Press(Key.Escape).Press(Key.F10).Frame().GoTo(One).Press(Key.Space);
        disk.Put(Manifest(One, "2.0.0", needs: ModDependency.Required(Absent)));

        screen.Press(Key.Enter).FinishCommit();

        disk.Engine.Pipeline.GetModsAtFault().Should().Equal(One);
        screen.Read().Should().Contain("The scene goes on without this mod.").And.NotContain("runs on in the version from before");
    }

    [Theory]
    [InlineData("en", "It needs the mod tests.words.absent, which is not there. Put it into the folder mods and open this window again.")]
    [InlineData("ru", "Ему нужен мод tests.words.absent, а его нет. Положите его в папку mods и откройте это окно снова.")]
    public void ARefusalForAModThatIsNotThere_IsNotCalledADamagedFile(string language, string why)
    {
        using ScreenHarness screen = Over(out DiskMenu disk, [Manifest(One)], [Manifest(Two)], Of(language));
        screen.GoTo(Two).Press(Key.Space);
        disk.Put(Manifest(Two, "2.0.0", needs: ModDependency.Required(Absent)));

        screen.Press(Key.Enter).FinishCommit();

        screen.Selected.Key.Should().Be(Two);
        screen.Picture.Details!.Boxes[0].Sentences.Should().Equal(why);
        screen.Picture.Details!.Boxes.Should().ContainSingle("the remark would say the same");
    }

    /// <summary>What it needs was off when the commit was refused, and joins the choice behind it.</summary>
    [Theory]
    [InlineData("en", "It needs the mod tests.words.two, which was off. That one now turns on with it: apply again.")]
    [InlineData("ru", "Ему нужен мод tests.words.two, а он был выключен. Теперь он включится вместе с ним: примените снова.")]
    public void ARefusalForAModThatWasOff_SaysThatItComesNow(string language, string why)
    {
        using ScreenHarness screen = Over(out DiskMenu disk, [Manifest(One)], [Manifest(Two)], Of(language));
        screen.GoTo(One).Press(Key.R);
        disk.Put(Manifest(One, "2.0.0", needs: ModDependency.Required(Two)));

        screen.Press(Key.Enter).FinishCommit();

        screen.Selected.Key.Should().Be(One);
        screen.Picture.Details!.Boxes[0].Sentences.Should().Equal(why);
        screen.Press(Key.Enter).FinishCommit().Screen.IsOpen.Should().BeFalse();
        disk.Engine.ActiveIds().Should().BeEquivalentTo(One, Two);
    }

    /// <summary>What it needs runs, and the player had only switched it off in the list.</summary>
    [Theory]
    [InlineData("en", "It needs the mod tests.words.two, which stays on now: apply again.")]
    [InlineData("ru", "Ему нужен мод tests.words.two, а тот теперь остаётся включённым: примените снова.")]
    public void ARefusalForAModThatRunsAndStaysAgain_DoesNotSayThatItTurnsOn(string language, string why)
    {
        using ScreenHarness screen = Over(
            out DiskMenu disk, [Manifest(Two), Manifest(One, needs: ModDependency.Required(Two))], language: Of(language));
        disk.Put(Manifest(One, "2.0.0"));
        disk.Rounds(2);
        screen.Frame().GoTo(One).Press(Key.R).GoTo(Two).Press(Key.Space);
        disk.Put(Manifest(One, "3.0.0", needs: ModDependency.Required(Two)));
        screen.Press(Key.Enter).FinishCommit();

        screen.GoTo(Two).Press(Key.Space).GoTo(One);

        disk.Row(Two).Change.Should().Be(ModChange.None);
        screen.Picture.Details!.Boxes[0].Sentences.Should().Equal(why);
    }

    /// <summary>A part of the scene cannot be taken out, but its mark can.</summary>
    [Theory]
    [InlineData("en", "The mod tests.words.two restarts too, and this does not fit its new version. Press R on tests.words.two first.")]
    [InlineData("ru", "Мод tests.words.two тоже перезапустится, и его новой версии это не подходит. Сначала нажмите R на нём.")]
    public void AMarkedPartOfTheScene_IsNotSaidToBeTakenOut(string language, string why)
    {
        var disk = new DiskMenu(Two);
        disk.Start(Manifest(One, needs: ModDependency.Optional(Library)), Manifest(Two, needs: ModDependency.Optional(Library)));
        disk.Put(Manifest(Two, "2.0.0", needs: ModDependency.Required(Library)));
        disk.Put(Manifest(Library));
        using ScreenHarness screen = Scenes.Open(ScreenHarness.Over(disk, Of(language)));
        screen.GoTo(Two).Press(Key.R).Press(Key.Enter).Frame(1f);

        screen.GoTo(One).Press(Key.R).Picture.FooterSecond.Should().Be(why);
        screen.GoTo(Two).Press(Key.R);
        disk.Row(One).Change.Should().Be(ModChange.None, "what the sentence advises has to help");
    }

    /// <summary>Alone the holder could restart, so nothing stands at its row.</summary>
    [Theory]
    [InlineData("en", "The new version of tests.words.one does not fit with this change.")]
    [InlineData("ru", "Новая версия мода tests.words.one не подходит к этому изменению.")]
    public void AHolderThatCouldRestartAlone_IsNotSaidToHoldTheReason(string language, string why)
    {
        using ScreenHarness screen = Over(
            out DiskMenu disk, [Manifest(One, needs: ModDependency.Optional(Library))],
            [Manifest(Library, needs: ModDependency.Required(Two))], Of(language));
        disk.Put(Replacing(Manifest(One, "2.0.0", needs: ModDependency.Optional(Library))));
        disk.Put(Replacing(Manifest(Two)));
        screen.Press(Key.Escape);
        Scenes.Open(screen).GoTo(Library);

        disk.Row(One).Reload!.IsPossible.Should().BeTrue();
        screen.Picture.Details!.Boxes[0].Sentences.Should().Contain(why);

        static ModManifest Replacing(ModManifest manifest) => new()
        {
            Id = manifest.Id, Name = manifest.Name, Version = manifest.Version, HotReload = true,
            Dependencies = manifest.Dependencies, Replaces = ["Some.System"],
        };
    }

    /// <summary>A refused commit leaves a library loaded, and then its folder is renamed. It never was at fault.</summary>
    [Theory]
    [InlineData("en", "A mod with this id is loaded in this scene already. Start the scene again; then turn it on here.")]
    [InlineData("ru", "Мод с таким id уже загружен в этой сцене. Запустите сцену заново и включите его здесь снова.")]
    public void ALibraryFromAnotherPlace_IsNotSaidToHaveBeenAtFault(string language, string why)
    {
        var disk = new DiskMenu();
        disk.Start(Manifest(One));
        disk.Put(MenuHarness.Manifest(Library, kind: ModKind.Shared));
        disk.Put(Manifest(Two));
        disk.PutCode(Two, ModKind.Regular, isBroken: true);
        using ScreenHarness screen = Scenes.Open(ScreenHarness.Over(disk, Of(language)));
        screen.GoTo(Library).Press(Key.Space).GoTo(Two).Press(Key.Space).Press(Key.Enter).FinishCommit();
        Directory.Move(disk.PathOf(Library), disk.PathOf(Library) + "-moved");
        disk.Put(Manifest(One, "2.0.0"));
        disk.Rounds(2);

        screen.Frame().GoTo(Library);

        Remarks(screen).Should().Equal(why);
    }

    /// <summary>The mod that was off started and wrote, and then the restart broke.</summary>
    [Theory]
    [InlineData("en", "New code had already started. What it wrote into the world stays. Start the scene again for a clean world.")]
    [InlineData(
        "ru", "Новый код уже успел запуститься. То, что он записал в мир, осталось. Запустите сцену заново, чтобы мир был чистым.")]
    public void ARefusalAfterANewModAndANewVersionHadStarted_SpeaksOfBoth(string language, string worldWritten)
    {
        var mods = new MenuHarness();
        mods.Start(Manifest(One));
        mods.Put(Manifest(Two), api => api.RegisterWorldSeeder(_ => { }));
        mods.PutVersion(
            Manifest(One, "2.0.0", needs: ModDependency.Required(Two)),
            api => api.RegisterWorldSeeder(_ => throw new InvalidOperationException("the world has no bed yet")));
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(mods, Of(language)));

        screen.GoTo(Two).Press(Key.Space).GoTo(One).Press(Key.R).Press(Key.Enter).FinishCommit();

        screen.Picture.List.Items.Where(row => row.IsRefused).Should().ContainSingle().Which.Key.Should().Be(One);
        screen.Picture.FooterSecond.Should().Be(worldWritten);
    }

    private static ScreenHarness Over(
        out DiskMenu disk, ModManifest[] running, ModManifest[]? off = null, Language language = Language.English)
    {
        disk = new DiskMenu();
        disk.Start(running);
        foreach (ModManifest manifest in off ?? [])
            disk.Put(manifest);
        return Scenes.Open(ScreenHarness.Over(disk, language));
    }

    private static ModManifest Manifest(string id, string version = "1.0.0", params ModDependency[] needs)
        => MenuHarness.Manifest(id, version: version, needs: needs);

    private static IReadOnlyList<string> Remarks(ScreenHarness screen)
        => screen.Picture.Details!.Boxes.Should().ContainSingle(box => box.Weight == DetailsWeight.Remarks).Subject.Sentences;

    private static Language Of(string code) => code == "ru" ? Language.Russian : Language.English;
}
