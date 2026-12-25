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
using DualFrontier.Modding.Tests.Pipeline;
using DualFrontier.Modding.Tests.Weather;
using DualFrontier.Runtime.Input;
using Xunit;

namespace DualFrontier.Modding.Tests.Screen;

/// <summary>
/// What the mod menu shows and says, over the real controller: each state, the reasons with what the player can do,
/// and what a commit will do, does and has done.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class ModMenuScreenTests
{
    private static readonly MenuTexts English = MenuTexts.In(Language.English);

    [Fact]
    public void TheModsOfThePlayer_StandBeforeThePartsOfTheGame_InTheOrderOfTheirNames()
    {
        MenuHarness mods = Scenes.Game();
        mods.PutUnreadable(Path.Combine("mods", "Aaa"), "no");
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(mods));

        screen.Picture.List.Items.Select(item => item.Name).Should().Equal(
            "Example Mod", "Weather", "Weather Contracts", "Aaa",
            "Vanilla Combat", "Vanilla Core", "Vanilla Inventory", "Vanilla Magic", "Vanilla Pawn", "Vanilla Scenario", "Vanilla World");
        screen.Picture.List.Group.Should().Be(4);
        screen.Read().Should().Contain("Parts of the scene").And.Contain("10 mods found, 8 running, 1 cannot be loaded");
    }

    /// <summary>The place in the list says nothing of the state, so a mod is found where it was.</summary>
    [Fact]
    public void AModKeepsItsRow_WhenItIsSwitched()
    {
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(Scenes.Game()));
        string[] before = [.. screen.Picture.List.Items.Select(item => item.Key)];

        screen.GoTo(Scenes.Broken).Press(Key.Space).GoTo(Scenes.Weather).Press(Key.Space).Press(Key.Enter).FinishCommit();

        Scenes.Open(screen).Picture.List.Items.Select(item => item.Key).Should().Equal(before);
    }

    [Fact]
    public void WhatTheCommitWillDo_StandsInTheFooter_AndApplyIsDimWhenThatIsNothing()
    {
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(Scenes.Game()));
        screen.Picture.PrimaryWorks.Should().BeFalse();
        screen.Read().Should().Contain("Nothing will change").And.Contain("Close");

        screen.GoTo(Scenes.Broken).Press(Key.Space).GoTo(Scenes.Weather).Press(Key.Space);

        screen.Picture.PrimaryWorks.Should().BeTrue();
        screen.Read().Should().Contain("Will turn on: Weather and Weather Contracts").And.Contain("Will turn off: Example Mod")
            .And.Contain("Weather needs Weather Contracts, so it turns on too.").And.Contain("Cancel");
        screen.GoTo(Scenes.Broken).Press(Key.Space);
        screen.Read().Should().NotContain("Will turn off");
    }

    /// <summary>
    /// A choice is not kept over a restart, and the player has to hear it before he applies it and when it is done. It
    /// stands behind what the last switch has to say.
    /// </summary>
    [Fact]
    public void HowLongAChoiceLasts_StandsBesideApply_AndInTheResult()
    {
        foreach (Language language in ScreenHarness.Languages)
        {
            using ScreenHarness screen = Scenes.Open(new ScreenHarness(Scenes.Game(), language));
            string lasts = screen.Texts[MenuText.ChoiceLasts];
            screen.Draw().Texts.Should().NotContain(lasts, "nothing is chosen");

            screen.GoTo(Scenes.Weather).Press(Key.Space);
            screen.Draw().Texts.Should().Contain(lasts).And.Contain(screen.Picture.FooterSecond!);
            screen.GoTo(Scenes.Broken).Picture.FooterSecond.Should().BeNull();
            screen.Draw().Texts.Should().Contain(lasts);

            screen.Press(Key.Enter).FinishCommit().Draw().Texts.Should().Contain(lasts);
        }
    }

    [Fact]
    public void WithLongNames_TheWordsOfTheLastSwitch_KeepTheLineToThemselves()
    {
        MenuHarness mods = Scenes.Game();
        mods.Put(Scenes.Manifest("tests.needed", new string('W', 60)));
        mods.Put(Scenes.Manifest(
            "tests.needing", "Needing", needs: ModDependency.Required("tests.needed", VersionConstraint.Parse("^0.1.0"))));
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(mods));

        screen.GoTo("tests.needing").Press(Key.Space).Picture.FooterNote.Should().NotBeNull();

        screen.Draw().Texts.Should().NotContain(English[MenuText.ChoiceLasts]).And.Contain(text => text.StartsWith("Needing needs WWW"));
    }

    [Fact]
    public void AModThatOthersNeed_IsTurnedOffWithThem_AfterAQuestion()
    {
        using ScreenHarness screen = Scenes.All["question-about-others"](Language.English);
        screen.Picture.Phase.Should().Be(MenuPhase.Asking);
        screen.Read().Should().Contain("Weather needs Weather Contracts.").And.Contain("Turn them off together?")
            .And.Contain("Keep").And.Contain("Turn off together");

        screen.Press(Key.Escape).Frame(1f).Screen.IsOpen.Should().BeTrue("it answers the question");
        screen.Picture.Plan.Should().ContainSingle("nothing has changed");
        screen.Press(Key.Space).Press(Key.Down).Picture.Phase.Should().Be(MenuPhase.Choosing, "who goes on has said no");
        screen.Picture.Plan.Should().ContainSingle();

        screen.Frame(1f).GoTo(Scenes.Contracts).Press(Key.Space).Click(MenuLayout.Secondary).Picture.Plan.Should().ContainSingle();
        screen.Frame(1f);
        screen.Press(Key.Space).Press(Key.Enter);
        screen.Picture.Plan.Should().BeEmpty();
        screen.Mods.Controller.State.Should().Be(ModMenuState.Editing, "Enter has answered and not applied");
    }

    /// <summary>The keys around the panel say what they do, and in a question that is something else.</summary>
    [Fact]
    public void TheKeysAroundThePanel_SayWhatTheyDoNow()
    {
        using ScreenHarness screen = Scenes.All["question-about-others"](Language.English);
        screen.Draw().Texts.Should().Contain(["keep", "turn off together"])
            .And.NotContain(["back to the scene", "apply", "switch on or off", "choose"]);

        screen.Press(Key.Escape);

        screen.Draw().Texts.Should().Contain(["back to the scene", "apply", "switch on or off", "choose"])
            .And.NotContain(["keep", "turn off together"]);
    }

    /// <summary>Whoever closes the menu ends what it was about: what he finds later is what is so.</summary>
    [Fact]
    public void AQuestionARemarkAndARefusal_EndWithTheMenu()
    {
        using ScreenHarness asked = Scenes.All["question-about-others"](Language.English);
        Reopened(asked).Picture.Phase.Should().Be(MenuPhase.Choosing);
        asked.Read().Should().NotContain("Turn them off together?").And.Contain("Nothing will change");

        using ScreenHarness told = Scenes.All["obstacles"](Language.English);
        told.Picture.FooterSecond.Should().Be(English[MenuText.SeeTheReason]);
        Reopened(told).Picture.FooterSecond.Should().NotBe(English[MenuText.SeeTheReason]);

        using ScreenHarness refused = Scenes.All["refused"](Language.English);
        Reopened(refused).Picture.Refusal.Should().BeEmpty();
        refused.Read().Should().NotContain("Nothing was changed").And.NotContain("refused").And.NotContain("The mod was not turned on");

        static ScreenHarness Reopened(ScreenHarness screen) => Scenes.Open(screen.Press(Key.F10));
    }

    [Fact]
    public void ALockedMod_SaysWhy_InTheListAndWhenItIsTried()
    {
        using ScreenHarness screen = Scenes.All["part-of-the-game"](Language.English);
        screen.Read().Should().Contain("Why it cannot be turned off")
            .And.Contain("This is a part of the scene and cannot be turned off.");

        screen.Press(Key.Space).Picture.FooterSecond.Should().Be(English[MenuText.SeeTheReason]);

        screen.Picture.Plan.Should().BeEmpty();
        screen.Press(Key.Down).Press(Key.Up).Picture.FooterSecond.Should().NotBe(English[MenuText.SeeTheReason]);
    }

    /// <summary>Every kind of obstacle and of error has a sentence of its own, and no two kinds of obstacle the same.</summary>
    [Fact]
    public void EveryReason_HasASentence()
    {
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(Scenes.Game(), Language.Russian));
        var words = new ModWords(screen.Picture.List, screen.Texts);
        EditableModInfo running = screen.Mods.Row(Scenes.Broken);

        string[] obstacles =
        [
            .. Enum.GetValues<SwitchObstacleKind>()
                .Select(kind => words.SentenceOf(new SwitchObstacle(kind, Scenes.Weather, "^0.2.0"), running)),
        ];
        obstacles.Should().OnlyHaveUniqueItems().And.OnlyContain(sentence => sentence.EndsWith('.'));
        obstacles[(int)SwitchObstacleKind.NeedsOtherVersion]
            .Should().Be("Ему нужен мод Weather версии 0.2.0 или новее (0.x), а здесь 0.1.0. Поставьте подходящую версию.");
        words.SentenceOf(new SwitchObstacle(SwitchObstacleKind.NeedsMod, "tests.nowhere"), running)
            .Should().StartWith("Ему нужен мод tests.nowhere, а его нет.");

        foreach (ValidationErrorKind kind in Enum.GetValues<ValidationErrorKind>())
            words.SentenceOf(new ValidationError("x", kind, "message")).Should().EndWith(".");
        words.SentenceOf(new ValidationError("x", ValidationErrorKind.WriteWriteConflict, "message", Scenes.Weather))
            .Should().StartWith("Он меняет то же, что и мод Weather.");
        foreach (ValidationWarningKind kind in Enum.GetValues<ValidationWarningKind>())
        {
            string? sentence = words.SentenceOf(new ValidationWarning("x", "message") { Kind = kind, OtherModId = Scenes.Weather });
            (sentence is null).Should().Be(kind == ValidationWarningKind.Other);
        }
    }

    [Theory]
    [InlineData("2.0.0", "2.0.0")]
    [InlineData("^2.0.0", "2.x")]
    [InlineData("^2.1.0", "2.1.0 or newer (2.x)")]
    public void AVersionThatIsAskedFor_IsSaidPlainly(string constraint, string expected)
        => new ModWords(MenuList.Empty, English).VersionIn(constraint).Should().Be(expected);

    [Fact]
    public void AModAtFault_ComesFirstIntoSight_WithEverythingThatIsKnown()
    {
        MenuHarness mods = Scenes.Game();
        mods.Put(Scenes.Manifest("tests.user", "Its User", needs: ModDependency.Required(Scenes.Broken)));
        mods.Engine.Apply("tests.user").Success.Should().BeTrue();
        using var screen = new ScreenHarness(Scenes.WithAFault(mods, "deliberate fault", times: 37));

        Scenes.Open(screen).Selected.Key.Should().Be(Scenes.Broken);

        string read = screen.Read();
        read.Should().Contain("Mod stopped at tick 0").And.Contain("System ExampleSystem broke during its regular work.")
            .And.Contain("The scene goes on without this mod.").And.Contain("Its User").And.Contain("deliberate fault")
            .And.Contain("CapabilityViolationException").And.Contain("37, the last at tick 0")
            .And.Contain("11 mods found").And.Contain("1 at fault").And.Contain("At fault, will turn off: Example Mod");
        screen.Picture.PrimaryWorks.Should().BeTrue("the mod leaves without another change");

        screen.Press(Key.Enter).FinishCommit();
        screen.Read().Should().Contain("Turned off at fault: Example Mod");
        screen.Mods.Engine.ActiveIds().Should().NotContain(Scenes.Broken);
        Scenes.Open(screen).GoTo(Scenes.Broken).Read().Should().Contain("It was stopped at tick 0").And.Contain("deliberate fault");
    }

    /// <summary>The engine runs the system of a mod inside one of its own, whose name says nothing to a player.</summary>
    [Fact]
    public void AFaultOfARealMod_NamesTheSystemOfTheMod()
    {
        using var folder = new TemporaryMods();
        folder.CopyFixture("Fixture.FaultyMod");
        using var engine = new ApplyHarness();
        var controller = new ModMenuController(engine.Pipeline, new DefaultModDiscoverer(folder.Root));
        controller.BeginEditing();
        controller.Toggle("tests.faulty").Should().Be(ToggleResult.Toggled);
        controller.Commit().Success.Should().BeTrue();
        controller.NameOf("tests.faulty").Should().Be("Faulty Pump");
        controller.NameOf("tests.nowhere").Should().Be("tests.nowhere");
        engine.Tick();

        ModFault fault = engine.Faults.ReadFaults().Should().ContainSingle().Subject;
        fault.First.System.Should().Be("Fixture.FaultyMod.PumpSystem");
        controller.BeginEditing();
        MenuList list = MenuList.Of(controller.GetEditableState(), [], refusal: null, English);
        new ModWords(list, English).DetailsOf(list.Items[0], []).Boxes[0].Sentences[0]
            .Should().Be("System PumpSystem broke during its regular work.");
    }

    [Theory]
    [InlineData("Some.Name.Space.Outer+Pump", ModActivity.Update, null, "System Pump broke during its regular work.")]
    [InlineData("Some.Pump`1[[Other.Water, Other, Version=1.0.0.0]]", ModActivity.EventHandler, "Some.Events.Drained", "System Pump broke when it was told of Drained.")]
    [InlineData("Some.Pump", ModActivity.EventHandler, null, "System Pump broke.")]
    [InlineData("Some.Pump", ModActivity.Other, null, "System Pump broke.")]
    [InlineData(null, ModActivity.Other, null, "The mod broke outside of its systems.")]
    [InlineData(Scenes.Broken + " (outside its systems)", ModActivity.EventHandler, "Some.Events.Drained", "The mod broke outside of its systems.")]
    public void WhatAModWasDoing_IsSaidPlainly(string? system, ModActivity activity, string? happened, string expected)
    {
        MenuHarness mods = Scenes.Game();
        mods.Engine.Faults.ReportFault(new ModFaultReport(Scenes.Broken, system, activity, happened, "Some.Exception", "text"));
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(mods));

        screen.Picture.Details!.Boxes[0].Sentences[0].Should().Be(expected);
    }

    [Fact]
    public void AModAtFault_ThatIsSwitchedOn_IsRestarted()
    {
        MenuHarness mods = Scenes.WithAFault(Scenes.Game(), "deliberate fault");
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(mods));

        screen.Press(Key.Space);

        screen.Read().Should().Contain("Will restart: Example Mod").And.Contain("will restart");
    }

    [Fact]
    public void ARefusedCommit_LeavesTheMenuOpen_AtTheReason()
    {
        using ScreenHarness screen = Scenes.All["refused"](Language.English);

        screen.Screen.IsOpen.Should().BeTrue();
        screen.Selected.Key.Should().Be("tests.bad");
        screen.Read().Should().Contain("Nothing was changed").And.Contain("refused").And.Contain("The mod was not turned on")
            .And.Contain("It broke while it was starting. Tell its author.").And.Contain("no entry for 'bed.double'")
            .And.Contain("Turn off the refused mods and apply again");
        screen.Log.Should().Contain("[WARNING][mods] a change of the mods was refused").And.Contain("tests.bad (MissingDependency)");

        screen.Press(Key.Space);
        screen.Read().Should().NotContain("refused").And.NotContain("Nothing was changed").And.Contain("Nothing will change");
        screen.Press(Key.Escape).Screen.IsOpen.Should().BeFalse();
        screen.Mods.Engine.Pipeline.IsRunning.Should().BeTrue();
    }

    /// <summary>
    /// A mod at fault leaves whatever becomes of the rest. The player reads what is off already, what Apply would do now,
    /// and what he can do, and he reads the first of these once more over the game.
    /// </summary>
    [Fact]
    public void ARefusedCommit_ThatHasTurnedModsOff_SaysSo_InTheFooterAndWhenThePlayerLeaves()
    {
        using ScreenHarness screen = Scenes.All["refused-after-a-drain"](Language.English);
        screen.Mods.Engine.ActiveIds().Should().NotContain(Scenes.Broken);
        screen.Draw().Texts.Should().Contain(
        [
            "Not all changes were accepted", "Already turned off: Example Mod", "Will turn on: Better Beds",
            English[MenuText.RefusedAdvice],
        ]).And.NotContain(English[MenuText.NothingChanged]);

        screen.Press(Key.Escape).Frame();

        screen.Screen.IsOpen.Should().BeFalse();
        screen.Read().Should().StartWith("Turned off at fault: Example Mod");
        screen.Frame((float)GameNotices.ResultStays).Screen.View.Should().BeNull();
        Scenes.Open(screen).Press(Key.Escape).Frame().Screen.View.Should().BeNull("this time nothing has happened");
    }

    /// <summary>The mod that the player wanted to turn off is still on, so nothing may say that it is off.</summary>
    [Fact]
    public void ARefusedCommit_BesideAModThatIsTakenOut_HasDoneNothing()
    {
        using ScreenHarness screen = Scenes.All["refused-beside-a-take-out"](Language.English);
        screen.Mods.Engine.ActiveIds().Should().Contain(Scenes.Broken);
        screen.Draw().Texts.Should().Contain(
        [
            English[MenuText.NothingChanged], "Will turn on: Better Beds", "Will turn off: Example Mod",
        ]).And.NotContain(English[MenuText.RefusedInPart]).And.NotContain(text => text.StartsWith("Already turned off"));

        screen.Press(Key.Escape).Frame().Screen.View.Should().BeNull();
    }

    [Fact]
    public void ARefusedCommit_ThatHasDoneNothing_LeavesNoNotice()
    {
        using ScreenHarness screen = Scenes.All["refused"](Language.English);
        screen.Draw().Texts.Should().Contain([English[MenuText.NothingChanged], "Will turn on: Better Beds"]);

        screen.Press(Key.Escape).Frame().Screen.View.Should().BeNull();
    }

    /// <summary>The menu closes after the commit that went well, so its notice speaks for the refused ones too.</summary>
    [Theory]
    [InlineData(false, "Turned off at fault: Example Mod")]
    [InlineData(true, "Restarted: Example Mod")]
    public void WhatARefusedCommitHasDone_StandsInTheResultOfTheNextOne(bool comesBack, string expected)
    {
        using ScreenHarness screen = Scenes.All["refused-after-a-drain"](Language.English);
        screen.GoTo("tests.bad").Press(Key.Space).GoTo(Scenes.Weather).Press(Key.Space);
        if (comesBack)
        {
            screen.Mods.PutCode(Scenes.Manifest(Scenes.Broken, "Example Mod"));
            screen.GoTo(Scenes.Broken).Press(Key.Space);
        }

        screen.Press(Key.Enter).FinishCommit();

        screen.Screen.IsOpen.Should().BeFalse(screen.Log);
        screen.Screen.Notices.Done.Select(clause => clause.Text)
            .Should().BeEquivalentTo(["Turned on: Weather and Weather Contracts", expected]);
    }

    /// <summary>
    /// The pipeline can find the fault with a mod that runs already. The player can turn off only what he has just
    /// turned on, so that is where he finds the reason.
    /// </summary>
    [Fact]
    public void AnErrorOfAModThatIsNoPartOfTheChange_StandsAtTheModsThatNeedIt()
    {
        MenuHarness mods = Scenes.Game();
        mods.Put(Scenes.Manifest("tests.user", "User", needs: ModDependency.Required(Scenes.Broken)));
        mods.Put(Scenes.Manifest("tests.user.of.user", "User of User", needs: ModDependency.Required("tests.user")));
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(mods));
        screen.GoTo("tests.user.of.user").Press(Key.Space).GoTo(Scenes.Weather).Press(Key.Space);

        MenuList list = Refused(new ValidationError(Scenes.Broken, ValidationErrorKind.IncompatibleVersion, "words of the pipeline"));

        list.Items.Where(item => item.IsRefused).Select(item => item.Key).Should().Equal("tests.user", "tests.user.of.user");
        DetailsBox box = new ModWords(list, English).DetailsOf(list.Items[list.IndexOf("tests.user")], []).Boxes[0];
        box.Title.Should().Be("The mod was not turned on");
        box.Sentences.Should().Equal(
            "The reason is the mod Example Mod.", "The versions do not fit together. Get a version of the mod that fits.");
        box.Verbatim.Should().Be("words of the pipeline");

        // Who has an error of his own keeps it.
        list = Refused(
            new ValidationError(Scenes.Broken, ValidationErrorKind.IncompatibleVersion, "of another"),
            new ValidationError("tests.user", ValidationErrorKind.MissingDependency, "of its own"));
        list.Items[list.IndexOf("tests.user")].Refusal!.Message.Should().Be("of its own");

        // The other side of a conflict is named at the mod that comes, and no third one is to blame.
        list = Refused(
            new ValidationError(Scenes.Weather, ValidationErrorKind.WriteWriteConflict, "one side", Scenes.World),
            new ValidationError(Scenes.World, ValidationErrorKind.WriteWriteConflict, "other side", Scenes.Weather));
        list.Items.Where(item => item.IsRefused).Select(item => item.Key).Should().Equal(Scenes.Weather);

        // An error that names no mod puts all that has come under suspicion.
        list = Refused(new ValidationError("a system of the engine", ValidationErrorKind.MissingDependency, "it threw"));
        list.Items.Count(item => item.IsRefused).Should().Be(4);

        // One that runs has nothing to do with those that come unless it needs one of them.
        list = Refused(new ValidationError(Scenes.World, ValidationErrorKind.CyclicDependency, "no order"));
        list.Items.Should().OnlyContain(item => !item.IsRefused);

        MenuList Refused(params ValidationError[] errors) => MenuList.Of(
            screen.Mods.Controller.GetEditableState(), [], new CommitResult(false, errors, [], [], []), English);
    }

    /// <summary>To turn off the refused mods is no advice when there are none.</summary>
    [Fact]
    public void WithoutARefusedModInTheList_TheFooterGivesTheReason()
    {
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(Scenes.Game()));
        var refusal = new CommitResult(
            false, [new ValidationError(Scenes.World, ValidationErrorKind.CyclicDependency, "no order")], [], [], []);
        MenuList list = MenuList.Of(screen.Mods.Controller.GetEditableState(), [], refusal, English);

        ChangeWords.AdviceAfter(refusal, list, English).Should().StartWith("Vanilla World. These mods need each other in a circle");
        ChangeWords.AdviceAfter(refusal with { Errors = [] }, list, English).Should().BeNull();
    }

    /// <summary>A start brings back what the game consists of, and what the player had switched on stays off.</summary>
    [Fact]
    public void AModThatOnlyARestartBringsBack_SaysHow()
    {
        using ScreenHarness screen = Scenes.All["locked-at-fault"](Language.English);
        ReasonsOf(screen).Should().Equal(
            "It is at fault, and Apply turns it off.",
            "After its fault it cannot run again in this scene. Start the scene again; then turn it on here.");

        screen.Mods.Fault(Scenes.World);
        Scenes.Open(screen.Press(Key.F10)).GoTo(Scenes.World);

        ReasonsOf(screen).Should().Equal(
            "It is at fault, and Apply turns it off.", "After its fault it runs again only when the scene is started again.");

        static IReadOnlyList<string> ReasonsOf(ScreenHarness screen)
            => screen.Picture.Details!.Boxes.Single(box => box.Weight == DetailsWeight.Reasons).Sentences;
    }

    /// <summary>The disk holds the mod twice, so it is there, and what the player has to do is something else.</summary>
    [Fact]
    public void ANeededMod_WhoseIdStandsTwice_IsNotCalledAbsent()
    {
        MenuHarness mods = Scenes.Game();
        mods.PutRepeated("tests.twice", "mods/a", "mods/b");
        mods.PutManifest(Scenes.Manifest("tests.needy", "Needy", needs: ModDependency.Required("tests.twice")));
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(mods)).GoTo("tests.needy");

        screen.Read().Should().Contain("It needs the mod tests.twice, which cannot be turned on. Look there for the reason.")
            .And.NotContain("not there");
    }

    /// <summary>The pipeline names what it cannot load by its path, and the player looks for the mod.</summary>
    [Fact]
    public void AModWhoseFileIsMissing_SaysSoInItsRow()
    {
        using var folder = new TemporaryMods();
        string path = folder.Write("tests.no.file", "regular", "Nothing.dll", "Nothing.Mod");
        using var engine = new ApplyHarness();
        var controller = new ModMenuController(engine.Pipeline, new DefaultModDiscoverer(folder.Root));
        controller.BeginEditing();
        controller.Toggle("tests.no.file").Should().Be(ToggleResult.Toggled);

        CommitResult result = controller.Commit();

        ValidationError error = result.Errors.Should().ContainSingle().Subject;
        error.ModId.Should().Be("tests.no.file");
        error.FileAtFault.Should().BeTrue();
        error.Message.Should().Contain(path);
    }

    [Fact]
    public void WhileACommitRuns_TheMenuNamesTheStepAndTheModAndHowFarItIs()
    {
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(Scenes.Game()));
        screen.GoTo(Scenes.Broken).Press(Key.Space).GoTo(Scenes.Weather).Press(Key.Space).Press(Key.Enter);
        var seen = new List<string>();
        float progress = 0f;
        while (screen.Mods.Controller.State == ModMenuState.Committing)
        {
            screen.Frame();
            if (screen.Picture.Phase != MenuPhase.Changing || screen.Picture.FooterLine is null)
                continue;
            seen.Add($"{screen.Picture.FooterLine} / {screen.Picture.FooterSecond}");
            screen.Picture.Progress.Should().BeInRange(progress, 1f);
            progress = screen.Picture.Progress;
        }

        seen.Distinct().Should().Contain(
        [
            "Checking that the mods fit together / 0 of 3", "Putting the mods into the scene / 0 of 3",
            "Turning off Example Mod / 0 of 3", "Waiting until Example Mod is gone / 1 of 3",
        ]).And.Contain(step => step.StartsWith("Starting Weather"));
    }

    [Fact]
    public void ACommitThatWentWell_ClosesTheMenu_AndSaysForSomeSecondsWhatItDid()
    {
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(Scenes.Game()));
        screen.GoTo(Scenes.Broken).Press(Key.Space).GoTo(Scenes.Weather).Press(Key.Space).Press(Key.Enter).FinishCommit();

        screen.Screen.IsOpen.Should().BeFalse();
        screen.Read().Should().Contain("Turned off: Example Mod").And.Contain("Weather");
        screen.Log.Should().Contain("[INFO][mods] the mods were changed: on: ").And.Contain("off: dualfrontier.example");
        screen.Frame((float)GameNotices.ResultStays - 1f).Screen.View.Should().NotBeNull();
        screen.Frame(1.1f).Screen.View.Should().BeNull();
    }

    [Fact]
    public void WhatACommitWarnsAbout_StaysLonger_AndIsFoundInTheMenuLater()
    {
        using ScreenHarness screen = Scenes.All["result-with-a-remark"](Language.English);
        const string Remark = "It can work with the mod tests.harvest";
        screen.Screen.Notices.Remarks.Should().ContainSingle().Which.Should().StartWith("Autumn. " + Remark);
        screen.Frame((float)GameNotices.RemarkStays - 1f).Screen.View.Should().NotBeNull();
        screen.Frame(2f).Screen.View.Should().BeNull();

        Scenes.Open(screen).GoTo("tests.optional").Read().Should().Contain("Remarks").And.Contain(Remark);
    }

    [Fact]
    public void WhatTheStartWarnedAbout_StandsAtItsMod()
    {
        ValidationWarning[] warnings =
        [
            new(Scenes.Broken, "left out") { Kind = ValidationWarningKind.TypesLeftOut },
            new(Scenes.World, "The words of somebody else."),
        ];
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(Scenes.Game(), warnings: warnings));

        screen.GoTo(Scenes.Broken).Read().Should().Contain("Remarks").And.Contain("It does not work in full");
        screen.GoTo(Scenes.World).Read().Should().Contain("The words of somebody else.");
        screen.GoTo(Scenes.Weather).Read().Should().NotContain("Remarks");
    }

    [Fact]
    public void AFolderWithoutAMod_IsARowThatSaysWhatToDo()
    {
        using ScreenHarness screen = Scenes.All["broken-folders"](Language.English);
        screen.Read().Should().Contain("BetterBeds").And.Contain("mods/BetterBeds").And.Contain("unreadable")
            .And.Contain("The mod cannot be read").And.Contain("Install the mod anew").And.Contain("is an invalid start of a value");
        screen.Press(Key.Space).Picture.FooterSecond.Should().Be(English[MenuText.SeeTheReason]);

        screen.Press(Key.Down).Read().Should().Contain("tests.twice").And.Contain("several times")
            .And.Contain("Keep one folder and delete the others").And.Contain("mods/Twice and mods/Twice (copy)");
    }

    [Fact]
    public void ADiskThatCannotBeRead_IsSaid_AndCanBeTriedAgain()
    {
        var mods = new MenuHarness { DiskFailure = new IOException("the disk is gone") };
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(mods));

        screen.Screen.IsOpen.Should().BeTrue();
        screen.Read().Should().Contain("The folder of the mods cannot be read").And.Contain("the disk is gone").And.Contain("Try again")
            .And.NotContain("Scene paused", "the game goes on").And.NotContain("Tick");
        screen.Log.Should().Contain("[WARNING][mods] the folder of the mods cannot be read").And.Contain("the disk is gone");
        screen.Press(Key.Enter).Picture.Phase.Should().Be(MenuPhase.DiskFailure);

        mods.DiskFailure = null;
        screen.Click(MenuLayout.Primary).Picture.Phase.Should().Be(MenuPhase.Choosing);
        screen.Read().Should().Contain("There are no mods").And.Contain("Scene paused");

        screen.Press(Key.Escape).Screen.IsOpen.Should().BeFalse();
    }

    [Fact]
    public void WhileTheTickRuns_TheMenuIsThere_AndCanBeClosed()
    {
        var hold = new Hold();
        using var screen = new ScreenHarness(new MenuHarness(hold));
        screen.Press(Key.F10).Read().Should().Contain("The scene is coming to a stop").And.NotContain("Scene paused");
        screen.Press(Key.Enter).Press(Key.Space).Press(Key.Down).Screen.IsOpen.Should().BeTrue();
        screen.Press(Key.Escape).Screen.IsOpen.Should().BeFalse();
        hold.IsHeld.Should().BeFalse();

        screen.Press(Key.F10).Frame().Picture.Phase.Should().Be(MenuPhase.Waiting);
        hold.IsStill = true;
        screen.Frame().Picture.Phase.Should().Be(MenuPhase.Choosing);
    }

    /// <summary>The end of the game takes the session away, whatever the menu shows.</summary>
    [Theory]
    [MemberData(nameof(ScenesTests.Names), MemberType = typeof(ScenesTests))]
    public void TheEndOfTheGame_ClosesTheMenu_InEveryState(string scene)
    {
        using ScreenHarness screen = Scenes.All[scene](Language.English);
        bool failed = screen.Controller.OpenFailure is not null;

        screen.Controller.Abandon();
        screen.Frame();

        screen.Screen.IsOpen.Should().Be(failed, "only that state has no session to lose");
    }

    /// <summary>The real mods, from the disk and with their code: they go in, run, and go out again.</summary>
    [Fact]
    public void TheWeather_GoesInAndOut_WithTheKeysAlone()
    {
        using var weather = new WeatherHarness();
        var controller = new ModMenuController(weather.Pipeline, new WeatherOnDisk());
        var engine = new MenuEngine(controller, () => 7, () => 0, () => [], [], new Core.Diagnostics.EngineLog(() => TextWriter.Null, () => TextWriter.Null));
        var menu = new ModMenuScreen(engine, English, () => Runtime.Ui.UiViewport.Fit(1280, 720), transitionLength: 0d);

        Do(Key.F10, Key.Home, Key.Space, Key.Enter);
        weather.Pipeline.GetActiveMods().Should().ContainSingle().Which.ModId.Should().Be(WeatherOnDisk.Weather);
        Read().Should().Contain("Turned on: Weather and Weather Contracts");
        weather.Tick(20);

        Do(Key.F10, Key.Down);
        Read().Should().Contain("library for other mods").And.Contain("It is a library for other mods and stays until the scene ends.").And.Contain("Why it cannot be turned off");
        Do(Key.Home, Key.Space, Key.Enter);
        weather.Pipeline.GetActiveMods().Should().BeEmpty();
        Read().Should().Contain("Turned off: Weather");

        void Do(params Key[] keys)
        {
            foreach (Key key in keys)
                menu.Take(new KeyPressedEvent(key));
            do
            {
                controller.Update();
                menu.Update(ScreenHarness.FrameTime);
            }
            while (controller.State == ModMenuState.Committing);
        }

        string Read() => string.Join(' ', DualFrontier.Tests.Shared.RecordingCanvas.Of(menu.View!, ScreenHarness.Fonts).Texts);
    }

    private sealed class Hold : ISimulationHold
    {
        public bool IsHeld { get; private set; }

        public bool IsStill { get; set; }

        public void Take() => IsHeld = true;

        public void Release() => IsHeld = false;
    }
}
