using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using Xunit;

namespace DualFrontier.Modding.Tests.Menu;

// Inside the namespace, because outside of it the name Manifest means the namespace of the tests of manifests.
using static StartGame;

/// <summary>
/// Which mod goes when not all that are switched on can start, a small world for each rule. A mod that goes without need is a
/// defect like one that starts and must not: a mod that was refused itself stays off until the player switches it on
/// again.
/// </summary>
public sealed class WhoIsLeftOutTests
{
    private const string A = "tests.start.a";
    private const string B = "tests.start.b";
    private const string C = "tests.start.c";
    private const string D = "tests.start.d";
    private const string Gone = "tests.start.gone";
    private const string Second = "kernel.publish:Other.Event";

    [Fact]
    public void ARecordCountsAgain_WhenItsModIsTakenOutWhileItWaits()
    {
        var game = new StartGame(switchedOn: [A, B]);
        game.Put(
            Manifest(Root),
            Manifest(A, asks: Capability, needs: [ModDependency.Optional(B), ModDependency.Optional(C)]),
            Manifest(B, gives: Capability, needs: ModDependency.Required(D)),
            Manifest(C, gives: Capability),
            Manifest(D));
        game.Off[B] = Broke;
        ModChoice choice = game.Open();
        choice.Switch(B);
        game.Delete(D);
        choice.Refresh(game.Discover(), afterRefusal: false);
        choice.LeftOut().Should().ContainSingle().Which.ModId.Should().Be(B);

        choice.Switch(B);

        choice.SwitchedOnByThePlayer().Should().Equal(A);
        choice.SwitchedOnAgain().Should().BeEmpty("the record of a mod that nobody asks for stays");
        choice.LeftOut().Should().BeEmpty();
        choice.CameAlong().Should().Equal(C);
        StartChoice start = StartChoice.Resolve(game.Discover(), [Root], choice.SwitchedOnByThePlayer(), game.Off.GetValueOrDefault);
        start.CameAlong.Should().Equal(C);
        start.LeftOut.Should().BeEmpty();
    }

    /// <summary>The one that is taken out was off, so that is again the reason for whoever needs it.</summary>
    [Fact]
    public void ARecordCountsAgain_ForThoseThatNeedItsMod_WhenItIsTakenOutWhileItWaits()
    {
        var game = new StartGame(switchedOn: [A, B, C]);
        game.Put(
            Manifest(Root), Manifest(A), Manifest(B, needs: ModDependency.Required(A)), Manifest(C, needs: ModDependency.Required(A)));
        game.Off[A] = Broke;
        ModChoice choice = game.Open();
        choice.Switch(A);
        choice.LeftOut().Should().BeEmpty();
        game.Put(Manifest(A, needs: ModDependency.Required(Gone)));
        choice.Refresh(game.Discover(), afterRefusal: false);
        choice.LeftOut().Should().HaveCount(3);

        choice.JudgeSwitch(A).Others.Should().BeEmpty();
        choice.Switch(A);

        choice.SwitchedOnByThePlayer().Should().Equal(B, C);
        choice.SwitchedOnAgain().Should().BeEmpty();
        choice.LeftOut().Should().HaveCount(2).And.OnlyContain(mod => mod.Reason.Contains(Broke.Reason));
        choice.CameAlong().Should().BeEmpty();
    }

    /// <summary>The same as when the choice had been applied in between.</summary>
    [Fact]
    public void ARecordCountsAgain_WhenTheDiskKeepsItsModOut()
    {
        var game = new StartGame();
        game.Put(
            Manifest(Root), Manifest(A, needs: ModDependency.Required(B)),
            Manifest(B, needs: ModDependency.Required(C)), Manifest(C));
        game.Off[B] = Broke;
        ModChoice choice = game.Open();
        choice.Switch(A);
        choice.SwitchedOnAgain().Should().Equal(B);

        game.Delete(C);
        choice.Refresh(game.Discover(), afterRefusal: false);
        choice.SwitchedOnAgain().Should().BeEmpty();
        game.Put(Manifest(C));
        choice.Refresh(game.Discover(), afterRefusal: false);

        choice.LeftOut().Should().ContainSingle().Which.Reason.Should().Contain(Broke.Reason);
        choice.CameAlong().Should().BeEmpty();
    }

    [Fact]
    public void AModThatDoesNotStartAnyway_TakesNoOtherAlong_ForItsVersion()
    {
        var game = new StartGame(switchedOn: [A, B, C]);
        game.Put(
            Manifest(Root),
            Manifest(A, needs: ModDependency.Optional(B, Version("^2.0.0"))),
            Manifest(B, needs: ModDependency.Required(C, Version("^2.0.0"))),
            Manifest(C));

        LeftOut(game).Should().Equal((B, ModLeftOut.Refused));
    }

    /// <summary>What lies in one mod counts first, because what needs it goes with it.</summary>
    [Fact]
    public void AModThatNeedsOneThatIsRefused_TakesNoOtherAlong_ForItsVersion()
    {
        var game = new StartGame(switchedOn: [A, B, C]);
        game.Put(
            Manifest(Root),
            Manifest(A, needs: ModDependency.Optional(B, Version("^2.0.0"))),
            Manifest(B, needs: ModDependency.Required(C)),
            Manifest(C, engine: "^99.0.0"));

        LeftOut(game).Should().Equal((B, ModLeftOut.NeedsAnother), (C, ModLeftOut.Refused));
    }

    [Fact]
    public void ACapability_IsAskedOfAnotherMod_WhenTheFirstLacksWhatItNeeds()
    {
        var game = new StartGame(switchedOn: A);
        game.Put(
            Manifest(Root),
            Manifest(A, asks: Capability, needs: [ModDependency.Optional(B), ModDependency.Optional(C)]),
            Manifest(B, gives: Capability, needs: ModDependency.Required(Gone)),
            Manifest(C, gives: Capability));

        LeftOut(game).Should().BeEmpty();
        game.Resolve().CameAlong.Should().Equal(C);
    }

    /// <summary>Only the one that cannot come is passed over, and not the one that would have asked it.</summary>
    [Fact]
    public void AGiverThatHasAnotherGiverItself_IsNotPassedOver()
    {
        const string InPlace = "tests.start.inplace", Last = "tests.start.last";
        var game = new StartGame(switchedOn: A);
        game.Put(
            Manifest(Root),
            Manifest(A, asks: Capability, needs: [ModDependency.Optional(B), ModDependency.Optional(Last)]),
            Manifest(B, gives: Capability, asks: Second, needs: [ModDependency.Optional(C), ModDependency.Optional(InPlace)]),
            Manifest(C, gives: Second, needs: ModDependency.Required(Gone)),
            Manifest(InPlace, gives: Second),
            Manifest(Last, gives: Capability));

        LeftOut(game).Should().BeEmpty();
        game.Resolve().CameAlong.Should().Equal(B, InPlace);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AWrongVersion_IsTheMatterOfTheModThatAsksForIt_WhenAnotherNeedsTheMod(bool isTheLibrarySwitchedOn)
    {
        var game = new StartGame(switchedOn: isTheLibrarySwitchedOn ? [A, B, C] : [A, B]);
        game.Put(
            Manifest(Root),
            Manifest(A, needs: ModDependency.Optional(C, Version("^2.0.0"))),
            Manifest(B, needs: ModDependency.Required(C)),
            Manifest(C));

        LeftOut(game).Should().Equal((A, ModLeftOut.Refused));
    }

    /// <summary>The add-on goes for the circle, and nobody is left who stands in the way of the mod itself.</summary>
    [Fact]
    public void AMod_IsNotLeftOut_ForACircleThatItsAddOnCloses()
    {
        var game = new StartGame(switchedOn: [A, B]);
        game.Put(
            Manifest(Root),
            Manifest(A, needs: ModDependency.Optional(C)),
            Manifest(B, needs: ModDependency.Required(C)),
            Manifest(C, needs: ModDependency.Required(A)));

        LeftOut(game).Should().Equal((B, ModLeftOut.NeedsAnother));

        game = Reopened(game, switchedOn: B);
        game.Menu.Toggle(A, withOthers: true).Should().Be(ToggleResult.Toggled);
        game.Row(A).LoadObstacles.Should().BeEmpty();
    }

    [Fact]
    public void AMod_IsNotLeftOut_ForTheVersionOfOneThatComesOnlyWithAModThatCannotStart()
    {
        var game = new StartGame(switchedOn: [B, C]);
        game.Put(
            Manifest(Root),
            Manifest(C, needs: ModDependency.Optional(D, Version("^2.0.0"))),
            Manifest(B, needs: [ModDependency.Required(C), ModDependency.Required(D)]),
            Manifest(D));

        LeftOut(game).Should().Equal((B, ModLeftOut.NeedsAnother));

        game = new StartGame(switchedOn: [B, C]);
        game.Put(
            Manifest(Root),
            Manifest(A),
            Manifest(B, needs: ModDependency.Optional(A, Version("^2.0.0"))),
            Manifest(C, needs: ModDependency.Required(A, Version("^2.0.0"))));

        LeftOut(game).Should().Equal((C, ModLeftOut.Refused));
    }

    /// <summary>The rival needs two that need each other, so it starts with nobody.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AMod_IsNotLeftOut_ForOneThatNeverStarts(bool isItARival)
    {
        const string InTheWay = "tests.start.x";
        var game = new StartGame(switchedOn: [InTheWay, B]);
        game.Put(
            Manifest(Root),
            Manifest(C, needs: ModDependency.Required(D)),
            Manifest(D, needs: ModDependency.Required(C)),
            Manifest(InTheWay, replaces: true, needs: ModDependency.Required(C)),
            Manifest(B, replaces: isItARival, needs: isItARival ? [] : [ModDependency.Optional(InTheWay, Version("^2.0.0"))]));

        LeftOut(game).Should().Equal((InTheWay, ModLeftOut.NeedsAnother));

        game = Reopened(game, switchedOn: InTheWay);
        game.Menu.Toggle(B, withOthers: true).Should().Be(ToggleResult.Toggled);
        game.Row(B).LoadObstacles.Should().BeEmpty();
    }

    /// <summary>One of the two rivals needs the other, so there is nothing for the player to say.</summary>
    [Fact]
    public void AMod_IsNotLeftOut_ForARivalThatNeedsIt()
    {
        var game = new StartGame(switchedOn: [A, B]);
        game.Put(Manifest(Root), Manifest(A, replaces: true), Manifest(B, replaces: true, needs: ModDependency.Required(A)));

        LeftOut(game).Should().Equal((B, ModLeftOut.Refused));
    }

    /// <summary>
    /// The rival could start alone, but not beside the mod that starts: it closes a circle with that one and the library it
    /// needs. So there is nothing for the player to say.
    /// </summary>
    [Fact]
    public void AMod_IsNotLeftOut_ForARivalInACircleWithOneThatStarts()
    {
        var game = new StartGame(switchedOn: [A, B, D]);
        game.Put(
            Manifest(Root),
            Manifest(A, asks: Capability, needs: ModDependency.Optional(C)),
            Manifest(B, replaces: true),
            Manifest(C, gives: Capability, needs: ModDependency.Optional(D)),
            Manifest(D, replaces: true, needs: ModDependency.Optional(A)));

        LeftOut(game).Should().Equal((D, ModLeftOut.Refused));
        game.Resolve().CameAlong.Should().Equal(C);
    }

    /// <summary>
    /// The one gets what it asks for from its rival, or from a library that does not suit the mod that starts. The rival does
    /// not need it.
    /// </summary>
    [Fact]
    public void AMod_IsNotLeftOut_ForARivalThatStartsWithNobodyElse()
    {
        var game = new StartGame(switchedOn: [A, B, D]);
        game.Put(
            Manifest(Root),
            Manifest(A, version: "2.0.0"),
            Manifest(B, replaces: true, asks: Capability, needs: [ModDependency.Optional(D), ModDependency.Optional(C)]),
            Manifest(C, gives: Capability, needs: ModDependency.Optional(A, Version("^1.0.0"))),
            Manifest(D, replaces: true, gives: Capability));

        LeftOut(game).Should().Equal((B, ModLeftOut.Refused));
        LeftOut(Reopened(game, switchedOn: [B, D])).Should().Equal(
            [(B, ModLeftOut.Refused), (D, ModLeftOut.Refused)], "without the mod in the way only the player can say");
    }

    /// <summary>
    /// Each row is a start of its own. One that tried each mod again that is of no use beside those that start would take as
    /// many times longer as there are such mods, and the player would see the menu stand still.
    /// </summary>
    [Fact]
    public void TheRows_AreFoundOut_WithoutATryForEachModThatNeverSuits()
    {
        const int Pairs = 20, MostForARow = 12;
        ModManifest[] libraries = Enumerable.Range(10, Pairs).Select(number => Manifest($"tests.start.l{number}")).ToArray();
        ModManifest[] disk =
        [
            Manifest(Root), .. libraries,
            .. libraries.Select(library => Manifest(library.Id + ".fan", needs: ModDependency.Optional(library.Id, Version("^2.0.0")))),
        ];
        var asked = new CountedJudgements();
        var choice = new ModChoice(
            asked, ModDiscovery.Of(disk.Select((manifest, folder) => new DiscoveredModInfo($"{folder}", manifest)).ToList()),
            new HashSet<string> { Root }, new HashSet<string>(), disk.Skip(1).Select(manifest => manifest.Id).ToArray());
        choice.LeftOut().Should().HaveCount(Pairs);
        asked.Count = 0;

        choice.Rows(faultOf: _ => null, hasNewVersion: _ => false).Should().HaveCount(disk.Length);

        asked.Count.Should().BeLessThan(disk.Length * MostForARow);
    }

    /// <summary>A mod that needs one of them does not decide for the player.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ModsThatExcludeEachOther_AllStayOut(bool isItByACircle)
    {
        var game = new StartGame(switchedOn: [A, B, C]);
        game.Put(
            Manifest(Root),
            Manifest(A, replaces: !isItByACircle, needs: isItByACircle ? [ModDependency.Optional(B)] : []),
            Manifest(B, replaces: !isItByACircle, needs: isItByACircle ? [ModDependency.Optional(A)] : []),
            Manifest(C, needs: ModDependency.Required(A)));

        LeftOut(game).Should().Equal((A, ModLeftOut.Refused), (B, ModLeftOut.Refused), (C, ModLeftOut.NeedsAnother));
    }

    [Fact]
    public void ACircle_IsNotOpenedAtAMod_ThatOneOutsideNeeds()
    {
        var game = new StartGame(switchedOn: [A, B]);
        game.Put(
            Manifest(Root),
            Manifest(A, needs: ModDependency.Required(C)),
            Manifest(B, needs: ModDependency.Required(C)),
            Manifest(C, needs: ModDependency.Optional(A)));

        LeftOut(game).Should().Equal((A, ModLeftOut.Refused));
        game.Resolve().CameAlong.Should().Equal(C);

        game = Reopened(game, switchedOn: A);
        game.Row(B).Switch.Others.Should().Equal([C], "the library starts with it");
        game.Menu.Toggle(B, withOthers: true).Should().Be(ToggleResult.Toggled);
        game.Row(A).LoadObstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.InACircle, C));
    }

    /// <summary>One outside that can do without the mod, or gets the same from another, does not hold it.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    [InlineData(true)]
    public void ACircle_IsOpenedAtAMod_ThatOnlyCameAlong(bool? asksTheOtherForTheCapability)
    {
        var game = new StartGame(switchedOn: asksTheOtherForTheCapability is null ? [A] : [A, D]);
        game.Put(
            Manifest(Root),
            Manifest(A, asks: Capability, needs: [ModDependency.Optional(B), ModDependency.Optional(C)]),
            Manifest(B, gives: Capability, needs: ModDependency.Optional(A)),
            Manifest(C, gives: Capability),
            Manifest(
                D, asks: asksTheOtherForTheCapability == true ? Capability : null,
                needs: [ModDependency.Optional(B), ModDependency.Optional(C)]));

        LeftOut(game).Should().BeEmpty();
        game.Resolve().CameAlong.Should().Equal(C);
    }

    /// <summary>The root mod never goes, so the rival of the root mod does not start, whoever else is there.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AModThatDoesNotSuitARootMod_TakesNoRivalAlong(bool isItByACircle)
    {
        var game = new StartGame(switchedOn: [A, B]);
        game.Put(
            Manifest(Root, needs: ModDependency.Optional(A, isItByACircle ? null : Version("^2.0.0"))),
            Manifest(A, replaces: true, needs: isItByACircle ? [ModDependency.Required(Root)] : []),
            Manifest(B, replaces: true));

        LeftOut(game).Should().Equal((A, ModLeftOut.Refused));
    }

    /// <summary>Two are to blame in one turn, and one of them only for the other.</summary>
    [Fact]
    public void AModInACircle_TakesNoRivalAlong()
    {
        var game = new StartGame(switchedOn: [A, B, C]);
        game.Put(
            Manifest(Root),
            Manifest(A, replaces: true, needs: ModDependency.Required(B)),
            Manifest(B, needs: ModDependency.Required(A)),
            Manifest(C, replaces: true));

        LeftOut(game).Should().Equal((A, ModLeftOut.Refused), (B, ModLeftOut.Refused));
    }

    [Fact]
    public void AModThatOnlyLeadsIntoACircle_IsNotRefusedItself()
    {
        var game = new StartGame(switchedOn: [A, B, C]);
        game.Put(
            Manifest(Root),
            Manifest(A, needs: ModDependency.Required(B)),
            Manifest(B, needs: ModDependency.Required(A)),
            Manifest(C, needs: ModDependency.Required(A)));

        LeftOut(game).Should().Equal((A, ModLeftOut.Refused), (B, ModLeftOut.Refused), (C, ModLeftOut.NeedsAnother));
    }

    [Fact]
    public void AModThatIsAgainstItself_GoesAlone_AndIsNotBroughtIn()
    {
        var game = new StartGame(switchedOn: A);
        game.Put(Manifest(Root), Manifest(A, needs: ModDependency.Required(B)), Manifest(B, replacesTwice: true), Manifest(C, replaces: true));

        LeftOut(game).Should().Equal((A, ModLeftOut.NeedsAnother));
        game.Resolve().WillStart.Should().Be(1);

        LeftOut(Reopened(game, switchedOn: [B, C])).Should().Equal([(B, ModLeftOut.Refused)], "it cannot start without its rival either");
        game.Put(Manifest(C, replacesTwice: true), Manifest(B, replaces: true));
        LeftOut(Reopened(game, switchedOn: [B, C])).Should().Equal([(C, ModLeftOut.Refused)], "the order of the ids says nothing");
    }

    /// <summary>
    /// What a mod would give that is not in the start is not known, and it can be another version tomorrow. Only when all that
    /// are named are there, nobody but the mod itself is left to blame.
    /// </summary>
    [Theory]
    [InlineData(false, false, ModLeftOut.NeedsAnother)]
    [InlineData(true, false, ModLeftOut.NeedsAnother)]
    [InlineData(true, true, ModLeftOut.Refused)]
    public void ACapabilityThatNobodyGives_IsForWantOfAnotherMod_WhileOneThatIsNamedIsNotIn(
        bool isOnTheDisk, bool isSwitchedOn, string kind)
    {
        var game = new StartGame(switchedOn: isSwitchedOn ? [A, B] : [A]);
        game.Put(Manifest(Root), Manifest(A, asks: Capability, needs: ModDependency.Optional(B)));
        if (isOnTheDisk)
            game.Put(Manifest(B));

        LeftOut(game).Should().Equal((A, kind));
    }

    [Fact]
    public void ARootModThatIsGone_IsWhatItsModsNeed_AndIsNotCounted()
    {
        var game = new StartGame(switchedOn: [A, B]);
        game.Put(Manifest(A, needs: ModDependency.Required(Root)), Manifest(B));

        LeftOut(game).Should().Equal((A, ModLeftOut.NeedsAnother));
        game.Resolve().WillStart.Should().Be(1);
    }

    [Fact]
    public void TheRecordOfARootMod_CountsForNothing()
    {
        var game = new StartGame(switchedOn: A);
        game.Put(
            Manifest(Root, gives: Capability),
            Manifest(A, asks: Capability, needs: [ModDependency.Optional(Root), ModDependency.Optional(B)]),
            Manifest(B, gives: Capability));
        game.Off[Root] = Broke;

        LeftOut(game).Should().BeEmpty();
        game.Resolve().CameAlong.Should().BeEmpty("the root mod is there and gives it");
    }

    /// <summary>Of two that are off neither is there, so the first that is named is the reason.</summary>
    [Fact]
    public void AModThatIsOff_IsNotForeseen()
    {
        var game = new StartGame(switchedOn: [A, B]);
        game.Put(
            Manifest(Root),
            Manifest(A, asks: Capability, needs: [ModDependency.Optional(C), ModDependency.Optional(D)]),
            Manifest(B, needs: ModDependency.Required(D)),
            Manifest(C, gives: Capability),
            Manifest(D, gives: Capability));
        game.Off[C] = Broke;
        game.Off[D] = Broke;
        game.Menu.BeginEditing();

        game.Row(A).LoadObstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeedsMod, C));
    }

    [Fact]
    public void AModThatCameAlong_AndLeavesWithWhatItNeeds_IsNamed()
    {
        var game = new StartGame(switchedOn: [A, C]);
        game.Put(
            Manifest(Root),
            Manifest(A, needs: ModDependency.Required(B)),
            Manifest(B, needs: ModDependency.Required(C)),
            Manifest(C));
        game.Menu.BeginEditing();

        game.Row(C).Switch.Others.Should().Equal(A, B);
    }

    /// <summary>
    /// One waits for the version of a mod that needs what it needs itself. Without that need the mod goes along, and then the
    /// one that waited could start and would bring in again what was taken out.
    /// </summary>
    [Fact]
    public void AModThatIsTakenOut_DoesNotComeAlongAgain_ForOneThatWaited()
    {
        var game = new StartGame(switchedOn: [A, B, C]);
        game.Put(
            Manifest(Root),
            Manifest(A),
            Manifest(B, needs: [ModDependency.Required(A), ModDependency.Optional(C, Version("^2.0.0"))]),
            Manifest(C, needs: ModDependency.Required(A)));
        game.Menu.BeginEditing();
        game.Row(B).LoadObstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeedsOtherVersion, C, "^2.0.0"));

        game.Row(A).Switch.Others.Should().Equal(C, B);
        game.Menu.Toggle(A, withOthers: true).Should().Be(ToggleResult.Toggled);

        game.Row(A).IsPendingActive.Should().BeFalse("the player has taken it out");
        game.Apply();
        game.SwitchedOn.Should().BeEmpty();
    }

    [Fact]
    public void TakingOutAModThatWaits_ForgetsNothingOfTheOthers()
    {
        var game = new StartGame(switchedOn: [A, B]);
        game.Put(Manifest(Root), Manifest(A), Manifest(B, needs: ModDependency.Required(Gone)));
        game.Off[A] = Broke;
        game.Menu.BeginEditing();
        game.Menu.Toggle(A).Should().Be(ToggleResult.Toggled);

        game.Row(B).Switch.Others.Should().BeEmpty();
        game.Menu.Toggle(B).Should().Be(ToggleResult.Toggled);
        game.Apply();

        game.SwitchedOn.Should().Equal(A);
        game.Off.Should().BeEmpty("he has switched it on again");
    }

    [Fact]
    public void ARecordCountsAgain_WhenTheModThatBroughtItsModAlongIsTakenOut()
    {
        var game = new StartGame();
        game.Put(
            Manifest(Root),
            Manifest(A, asks: Capability, needs: [ModDependency.Optional(C), ModDependency.Optional(D)]),
            Manifest(B, needs: ModDependency.Required(C)),
            Manifest(C, gives: Capability),
            Manifest(D, gives: Capability));
        game.Off[C] = Broke;
        game.Menu.BeginEditing();
        game.Menu.Toggle(B, withOthers: true).Should().Be(ToggleResult.Toggled);
        game.Menu.Toggle(B).Should().Be(ToggleResult.Toggled);

        game.Row(A).Switch.Others.Should().Equal(D);
    }

    /// <summary>Nobody has switched on what came with the disk, so it is no change of the choice.</summary>
    [Fact]
    public void WhatTheDiskAddsToTheKeptChoice_IsNoChange()
    {
        var game = new StartGame(switchedOn: A);
        game.Put(Manifest(Root), Manifest(A, needs: ModDependency.Required(B)));
        ModChoice choice = game.Open();
        choice.ChangeOf(B).Should().Be(ModChange.None);

        game.Put(Manifest(B));
        choice.Refresh(game.Discover(), afterRefusal: false);

        choice.CameAlong().Should().Equal(B);
        choice.ChangeOf(B).Should().Be(ModChange.None);
    }

    /// <summary>
    /// A crash between the two calls may leave a mod off that shall run, and the player switches it on once more. The other
    /// way round it would be on and not in the list, and nothing would say so.
    /// </summary>
    [Fact]
    public void TheChoiceIsKept_BeforeARecordIsForgotten()
    {
        var game = new StartGame();
        game.Put(Manifest(Root), Manifest(A));
        var done = new List<string>();
        var menu = new StartChoiceController(
            game, [Root], () => [], modId => modId == A ? Broke : null, keep: modIds => done.Add($"keep {string.Join(",", modIds)}"),
            forgetOff: modId => done.Add($"forget {modId}"));
        menu.BeginEditing();
        menu.Toggle(A).Should().Be(ToggleResult.Toggled);

        menu.BeginCommit().Should().BeTrue();

        done.Should().Equal($"keep {A}", $"forget {A}");
        menu.LastCommit.Should().NotBeNull();
        menu.BeginEditing();
        menu.LastCommit.Should().BeNull("it speaks of the session before");
    }

    private sealed class CountedJudgements : ILoadedMods
    {
        private readonly NothingLoaded _nothing = new();

        public int Count { get; set; }

        public IReadOnlyList<ActiveModInfo> GetActiveMods() => _nothing.GetActiveMods();

        public IReadOnlyList<ActiveModInfo> GetSharedMods() => _nothing.GetSharedMods();

        public IReadOnlyList<string> GetModsAtFault() => _nothing.GetModsAtFault();

        public ModFault? GetLastFault(string modId) => _nothing.GetLastFault(modId);

        public ModManifest? ManifestAtLoad(DiscoveredModInfo mod) => _nothing.ManifestAtLoad(mod);

        public IReadOnlyList<ValidationError> JudgeManifests(
            IReadOnlyDictionary<string, ModManifest> arriving, IReadOnlyDictionary<string, ModManifest> staying)
        {
            Count++;
            return _nothing.JudgeManifests(arriving, staying);
        }

        public IReadOnlyList<string> InOrderOfLeaving(IReadOnlyCollection<string> modIds) => _nothing.InOrderOfLeaving(modIds);
    }

    private static VersionConstraint Version(string text) => VersionConstraint.Parse(text);

    private static IEnumerable<(string ModId, string Kind)> LeftOut(StartGame game)
        => game.Resolve().LeftOut.Select(mod => (mod.ModId, mod.Kind));

    // The menu over the same disk with another kept choice.
    private static StartGame Reopened(StartGame game, params string[] switchedOn)
    {
        var next = new StartGame(switchedOn);
        next.Put(game.Discover().Mods.Select(mod => mod.Manifest).ToArray());
        next.Menu.BeginEditing();
        return next;
    }
}
