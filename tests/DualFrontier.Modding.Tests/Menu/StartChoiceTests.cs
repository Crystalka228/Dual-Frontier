using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Application.Settings;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Modding;
using DualFrontier.Modding.Tests.Pipeline;
using Xunit;

namespace DualFrontier.Modding.Tests.Menu;

/// <summary>
/// The choice of mods where no scene runs, and what a start makes of it. Both must say the same: what the menu shows as
/// chosen and without an obstacle starts, and nothing else does.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class StartChoiceTests
{
    private const string Root = "tests.start.root";
    private const string Mod = "tests.start.mod";
    private const string Library = "tests.start.library";
    private const string Other = "tests.start.other";

    // No mod is named in it, so whoever declares it can give it.
    private const string Capability = "kernel.publish:Some.Event";

    private static readonly ModOffRecord Broke = new("fault", "It broke.", "0.9.0", 2000, "2026-12-24T10:15:00Z");

    [Fact]
    public void WithoutASession_TheChoiceIsMadeFromManifestsAlone()
    {
        var game = new Game();
        game.Put(Manifest(Root), Manifest(Library, kind: ModKind.Shared), Manifest(Mod, needs: ModDependency.Required(Library)));

        game.Menu.RunsAScene.Should().BeFalse();
        game.Menu.BeginEditing();

        game.Menu.State.Should().Be(ModMenuState.Editing);
        game.Menu.GetEditableState().Should().OnlyContain(row => !row.IsCurrentlyActive && row.Reload == null && row.Fault == null);
        game.Row(Mod).Switch.Others.Should().Equal(Library);
        game.Menu.Toggle(Mod).Should().Be(ToggleResult.NeedsOthers);
        game.Menu.Toggle(Mod, withOthers: true).Should().Be(ToggleResult.Toggled);
        game.Row(Library).Change.Should().Be(ModChange.PutIn);
        game.Menu.Reload(Mod).Should().Be(ToggleResult.NoSession);
        game.Menu.NameOf(Mod).Should().Be(Mod);

        game.Menu.Cancel();
        game.Menu.IsEditing.Should().BeFalse();
        game.SwitchedOn.Should().BeEmpty("nothing was applied");
        game.Menu.Toggle(Mod).Should().Be(ToggleResult.NoSession);
    }

    [Fact]
    public void ARootMod_CannotBeSwitchedOff_AlsoWhenNothingRuns()
    {
        var game = new Game();
        game.Put(Manifest(Root), Manifest(Mod));
        game.Menu.BeginEditing();

        EditableModInfo row = game.Row(Root);

        row.IsPendingActive.Should().BeTrue("the scene starts with it, whatever is kept");
        row.Change.Should().Be(ModChange.None);
        row.Switch.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.RootMod));
        game.Menu.Toggle(Root).Should().Be(ToggleResult.RejectedRootMod);
        game.Apply();
        game.SwitchedOn.Should().BeEmpty("a root mod is no choice of the player");
    }

    [Fact]
    public void WhatTheManifestsRefuse_IsNotOffered()
    {
        const string New = "tests.start.new", Alone = "tests.start.alone", Rival = "tests.start.rival";
        var game = new Game();
        game.Put(
            Manifest(Root, replaces: true),
            Manifest(New, engine: "^99.0.0"),
            Manifest(Alone, needs: ModDependency.Required("tests.start.nowhere")),
            Manifest(Rival, replaces: true),
            Manifest(Library),
            Manifest(Mod, needs: ModDependency.Required(Library, VersionConstraint.Parse("^2.0.0"))));
        game.Menu.BeginEditing();

        game.Row(New).Switch.Obstacles.Should().ContainSingle().Which.Kind.Should().Be(SwitchObstacleKind.NeedsOtherEngine);
        game.Row(Alone).Switch.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeedsMod, "tests.start.nowhere"));
        game.Row(Rival).Switch.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.ReplacesTheSame, Root));
        game.Row(Mod).Switch.Obstacles.Should().ContainSingle().Which.Kind.Should().Be(SwitchObstacleKind.NeedsOtherVersion);
        foreach (string modId in new[] { New, Alone, Rival, Mod })
        {
            game.Menu.CanToggle(modId).Should().BeFalse();
            game.Menu.Toggle(modId, withOthers: true).Should().NotBe(ToggleResult.Toggled);
        }
    }

    [Fact]
    public void Apply_KeepsWhatThePlayerSwitchedOn_NotWhatCameAlong()
    {
        var game = new Game();
        game.Put(Manifest(Root), Manifest(Library), Manifest(Mod, needs: ModDependency.Required(Library)), Manifest(Other));
        game.Menu.BeginEditing();
        game.Menu.Toggle(Mod, withOthers: true);
        game.Menu.Toggle(Other);

        game.Apply();

        game.SwitchedOn.Should().Equal(Mod, Other);
        game.Menu.State.Should().Be(ModMenuState.Closed);
        game.Menu.LastCommit!.Success.Should().BeTrue();
        game.Menu.BeginEditing();
        game.Row(Library).IsPendingActive.Should().BeTrue("it comes along again");
        game.Menu.Toggle(Mod).Should().Be(ToggleResult.Toggled, "what only came along with it leaves with it and is not asked about");
        game.Row(Library).Change.Should().Be(ModChange.TakeOut);
    }

    [Fact]
    public void NothingIsAChange_UntilTheChoiceDiffersFromTheKeptOne()
    {
        var game = new Game(switchedOn: Mod);
        game.Put(Manifest(Root), Manifest(Library), Manifest(Mod, needs: ModDependency.Required(Library)), Manifest(Other));
        game.Menu.BeginEditing();

        game.Menu.GetEditableState().Should().OnlyContain(row => row.Change == ModChange.None);
        game.Menu.Toggle(Mod);
        game.Menu.Toggle(Other);
        game.Changes().Should().BeEquivalentTo([(Library, ModChange.TakeOut), (Mod, ModChange.TakeOut), (Other, ModChange.PutIn)]);

        game.Menu.Toggle(Mod, withOthers: true);
        game.Menu.Toggle(Other);
        game.Changes().Should().BeEmpty("it is the kept choice again");
    }

    [Fact]
    public void AChosenModThatIsGone_IsAnItem_AndCanBeRemoved()
    {
        var game = new Game(switchedOn: [Mod, Other]);
        game.Put(Manifest(Root), Manifest(Other));
        game.Menu.BeginEditing();

        game.Menu.ChosenButNotOnDisk.Should().Equal(Mod);
        game.Menu.GetEditableState().Should().NotContain(row => row.ModId == Mod);
        game.Apply();
        game.SwitchedOn.Should().Equal([Mod, Other], "nobody has taken it out");

        game.Menu.BeginEditing();
        long before = game.Menu.Revision;
        game.Menu.Toggle(Mod).Should().Be(ToggleResult.Toggled);
        game.Menu.Revision.Should().BeGreaterThan(before);
        game.Menu.ChosenButNotOnDisk.Should().BeEmpty();
        game.Menu.Toggle(Mod).Should().Be(ToggleResult.UnknownMod, "it was only there to be taken out");
        game.Apply();
        game.SwitchedOn.Should().Equal(Other);
    }

    [Fact]
    public void AModThatIsOffAfterAnError_ShowsWhy_AndSwitchingItOnForgetsIt()
    {
        var game = new Game(switchedOn: Mod);
        game.Put(Manifest(Root), Manifest(Mod));
        game.Off[Mod] = Broke;
        game.Menu.BeginEditing();

        game.Row(Mod).OffAfterError.Should().Be(Broke);
        game.Row(Mod).IsPendingActive.Should().BeFalse();
        game.Row(Mod).Change.Should().Be(ModChange.None);
        game.Apply();
        game.Off.Should().ContainKey(Mod, "the player has not asked for it");
        game.SwitchedOn.Should().Equal(Mod);

        game.Menu.BeginEditing();
        game.Menu.Toggle(Mod).Should().Be(ToggleResult.Toggled);
        game.Row(Mod).Change.Should().Be(ModChange.PutIn);
        game.Row(Mod).OffAfterError.Should().BeNull("it is to run again");
        game.Off.Should().ContainKey(Mod, "nothing is applied yet");
        game.Apply();

        game.Off.Should().BeEmpty();
        game.Resolve().Groups.Should().ContainSingle().Which.Should().Equal(Mod);
    }

    [Fact]
    public void Resolve_GivesGroups_AndWhatCameAlong()
    {
        const string Far = "tests.start.far";
        var game = new Game(switchedOn: [Mod, Other, Root, "tests.start.gone"]);
        game.Put(
            Manifest(Root),
            Manifest(Far, kind: ModKind.Shared),
            Manifest(Library, needs: [ModDependency.Required(Far), ModDependency.Required(Root)]),
            Manifest(Mod, needs: ModDependency.Required(Library)),
            Manifest(Other, needs: [ModDependency.Required(Far), ModDependency.Optional("tests.start.nowhere")]),
            Manifest("tests.start.unasked"));

        StartChoice choice = game.Resolve();

        choice.Groups.Should().HaveCount(2);
        choice.Groups[0].Should().Equal(Far, Library, Mod);
        choice.Groups[1].Should().Equal(Far, Other);
        choice.CameAlong.Should().Equal(Far, Library);
        choice.LeftOut.Should().ContainSingle().Which.Should().Match<ModLeftOut>(
            mod => mod.ModId == "tests.start.gone" && mod.Kind == ModLeftOut.NotOnDisk && mod.Version == "");
        choice.WillStart.Should().Be(5, "the root mod starts too");
    }

    /// <summary>Only a mod that is to blame itself gets a record, so the kinds have to be told apart.</summary>
    [Fact]
    public void Resolve_TellsAModThatWasRefused_FromOneThatNeedsAnother()
    {
        const string New = "tests.start.new", NeedsNew = "tests.start.neednew";
        var game = new Game(switchedOn: [New, NeedsNew, Mod, Library, Other]);
        game.Put(
            Manifest(Root),
            Manifest(New, engine: "^99.0.0"),
            Manifest(NeedsNew, needs: ModDependency.Required(New)),
            Manifest(Library),
            Manifest(Mod, needs: ModDependency.Required(Library)),
            Manifest(Other));
        game.Off[Library] = Broke;

        StartChoice choice = game.Resolve();

        choice.Groups.Should().ContainSingle().Which.Should().Equal(Other);
        choice.LeftOut.Select(mod => (mod.ModId, mod.Kind)).Should().BeEquivalentTo(
        [
            (New, ModLeftOut.Refused), (NeedsNew, ModLeftOut.NeedsAnother),
            (Mod, ModLeftOut.NeedsAnother), (Library, ModLeftOut.Off),
        ]);
        choice.LeftOut.Single(mod => mod.ModId == Library).Should().Be(
            new ModLeftOut(Library, ModLeftOut.Off, Broke.Reason, Broke.Version));
        choice.LeftOut.Single(mod => mod.ModId == Mod).Reason.Should().Contain(Library).And.Contain(Broke.Reason);
        choice.LeftOut.Should().OnlyContain(mod => mod.Version != "");
    }

    /// <summary>A mod that is refused for its own sake is no partner in a conflict: it does not start.</summary>
    [Fact]
    public void Resolve_DoesNotLeaveOutAMod_ForAnotherOneThatDoesNotStart()
    {
        var game = new Game(switchedOn: [Mod, Other]);
        game.Put(
            Manifest(Root),
            Manifest(Mod, replaces: true, needs: ModDependency.Required("tests.start.nowhere")),
            Manifest(Other, replaces: true));

        game.Resolve().Groups.Should().ContainSingle().Which.Should().Equal(Other);

        game.Put(Manifest(Mod, replaces: true));
        game.Resolve().Groups.Should().BeEmpty("nobody but the player can say which of the two");
        game.Menu.BeginEditing();
        game.Row(Mod).IsPendingActive.Should().BeTrue("he has not taken it out");
        game.Row(Mod).LoadObstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.ReplacesTheSame, Other));
        game.Menu.Toggle(Mod).Should().Be(ToggleResult.Toggled);
        game.Row(Other).LoadObstacles.Should().BeEmpty();
        game.Row(Mod).Switch.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.ReplacesTheSame, Other));
    }

    /// <summary>A mod that waits for another one stays chosen, and starts as soon as that one does.</summary>
    [Fact]
    public void AModThatNeedsOneThatIsOff_StaysChosen_AndStartsWithIt()
    {
        var game = new Game(switchedOn: Mod);
        game.Put(Manifest(Root), Manifest(Library), Manifest(Mod, needs: ModDependency.Required(Library)));
        game.Off[Library] = Broke;
        game.Menu.BeginEditing();

        game.Row(Mod).IsPendingActive.Should().BeTrue();
        game.Row(Mod).LoadObstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeedsMod, Library));
        game.Row(Library).OffAfterError.Should().Be(Broke, "a start does not take it in by itself");
        game.Menu.Toggle(Library).Should().Be(ToggleResult.Toggled);
        game.Row(Mod).LoadObstacles.Should().BeEmpty();
        game.Apply();

        game.Off.Should().BeEmpty();
        game.Resolve().Groups.Should().HaveCount(2);
    }

    /// <summary>The player is told that the library comes along, so its record goes as well.</summary>
    [Fact]
    public void AModThatIsOff_AndComesAlong_IsForgottenToo()
    {
        var game = new Game();
        game.Put(Manifest(Root), Manifest(Library), Manifest(Mod, needs: ModDependency.Required(Library)));
        game.Off[Library] = Broke;
        game.Menu.BeginEditing();

        game.Row(Mod).Switch.Others.Should().Equal(Library);
        game.Menu.Toggle(Mod, withOthers: true).Should().Be(ToggleResult.Toggled);
        game.Apply();

        game.SwitchedOn.Should().Equal(Mod);
        game.Off.Should().BeEmpty();
        game.Resolve().Groups.Should().ContainSingle().Which.Should().Equal(Library, Mod);
    }

    /// <summary>
    /// A capability that several mods can give is asked of one that is there anyway, and not of one that does not fit.
    /// </summary>
    [Theory]
    [InlineData(null, true)]
    [InlineData("^2.0.0", false)]
    public void ACapability_ComesFromTheModThatFits(string? versionOfTheFirst, bool isTheSecondNeededAnyway)
    {
        const string First = "tests.start.giver.one", Second = "tests.start.giver.two";
        VersionConstraint? version = versionOfTheFirst is null ? null : VersionConstraint.Parse(versionOfTheFirst);
        var game = new Game(switchedOn: isTheSecondNeededAnyway ? [Mod, Other] : [Mod]);
        game.Put(
            Manifest(Root),
            Manifest(First, gives: Capability),
            Manifest(Second, gives: Capability),
            Manifest(Mod, asks: Capability, needs: [ModDependency.Optional(First, version), ModDependency.Optional(Second)]),
            Manifest(Other, needs: ModDependency.Required(Second)));

        StartChoice choice = game.Resolve();

        choice.LeftOut.Should().BeEmpty();
        choice.CameAlong.Should().Equal(Second);
        choice.Groups[0].Should().Equal(Second, Mod);
    }

    /// <summary>What comes along does not depend on the order of the switches, so it can be another mod after one.</summary>
    [Fact]
    public void ASwitchOff_NamesTheModThatComesInsteadOfAnother()
    {
        const string First = "tests.start.giver.one", Second = "tests.start.giver.two";
        var game = new Game(switchedOn: [Mod, Other]);
        game.Put(
            Manifest(Root),
            Manifest(First, gives: Capability),
            Manifest(Second, gives: Capability),
            Manifest(Mod, asks: Capability, needs: [ModDependency.Optional(First), ModDependency.Optional(Second)]),
            Manifest(Other, needs: ModDependency.Required(Second)));
        game.Menu.BeginEditing();

        game.Row(Other).Switch.Others.Should().Equal(First);
        game.Menu.Toggle(Other).Should().Be(ToggleResult.NeedsOthers);
        game.Menu.Toggle(Other, withOthers: true).Should().Be(ToggleResult.Toggled);
        game.Changes().Should().BeEquivalentTo([(Other, ModChange.TakeOut), (Second, ModChange.TakeOut), (First, ModChange.PutIn)]);
        game.Apply();
        game.Resolve().CameAlong.Should().Equal(First);
    }

    /// <summary>
    /// A mod that the player has switched on does not go for one that only came along, and of two that came along one is
    /// enough. The capability comes from elsewhere then.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OfTwoRivals_OneThatCameAlong_GivesWay(bool isTheOtherSwitchedOn)
    {
        const string Rival = "tests.start.a", First = "tests.start.giver.one", Second = "tests.start.giver.two";
        var game = new Game(switchedOn: isTheOtherSwitchedOn ? [Mod, Rival] : [Mod, Other]);
        game.Put(
            Manifest(Root),
            Manifest(Rival, replaces: true),
            Manifest(First, replaces: true, gives: Capability),
            Manifest(Second, gives: Capability),
            Manifest(Mod, asks: Capability, needs: [ModDependency.Optional(First), ModDependency.Optional(Second)]),
            Manifest(Other, needs: ModDependency.Required(Rival)));

        StartChoice choice = game.Resolve();

        choice.LeftOut.Should().BeEmpty();
        choice.CameAlong.Should().Equal(isTheOtherSwitchedOn ? [Second] : [Rival, Second]);
    }

    /// <summary>The scene does not start without its root mods, so it is never one of them that goes.</summary>
    [Fact]
    public void WhatARootModDoesNotFit_IsLeftOut()
    {
        var game = new Game(switchedOn: Mod);
        game.Put(Manifest(Root, needs: ModDependency.Optional(Mod, VersionConstraint.Parse("^2.0.0"))), Manifest(Mod));

        game.Resolve().LeftOut.Should().ContainSingle().Which.Kind.Should().Be(ModLeftOut.Refused);

        game.Menu.BeginEditing();
        game.Row(Mod).LoadObstacles.Should().ContainSingle().Which.Kind.Should().Be(SwitchObstacleKind.NotTheVersionNeeded);
        game.Menu.Toggle(Mod).Should().Be(ToggleResult.Toggled);
        game.Row(Mod).CanToggle.Should().BeFalse("it can be taken out and not put in again");
        game.Row(Root).IsPendingActive.Should().BeTrue();
    }

    /// <summary>The folders are named as a problem of the disk, so the id is not said to be gone as well.</summary>
    [Fact]
    public void AChosenModThatIsThereTwice_IsNotCalledGone_AndIsKept()
    {
        var game = new Game(switchedOn: Mod) { ThereTwice = Mod };
        game.Put(Manifest(Root), Manifest(Mod));
        game.Menu.BeginEditing();

        game.Menu.ChosenButNotOnDisk.Should().BeEmpty();
        game.Menu.DiscoveryProblems.Should().ContainSingle().Which.RepeatedId.Should().Be(Mod);
        game.Menu.Toggle(Mod).Should().Be(ToggleResult.RejectedRepeatedId);
        game.Resolve().LeftOut.Should().ContainSingle().Which.Kind.Should().Be(ModLeftOut.NotOnDisk);
        game.Apply();
        game.SwitchedOn.Should().Equal(Mod);
    }

    [Fact]
    public void AFolderThatCannotBeRead_OpensNoSession()
    {
        var game = new Game { DiskFailure = new IOException("no disk") };

        game.Menu.BeginEditing();

        game.Menu.IsEditing.Should().BeFalse();
        game.Menu.OpenFailure.Should().Contain("no disk");
        game.Menu.BeginCommit().Should().BeFalse();
        game.DiskFailure = null;
        game.Menu.BeginEditing();
        game.Menu.OpenFailure.Should().BeNull();
        game.Menu.IsEditing.Should().BeTrue();
    }

    /// <summary>
    /// Whatever the player chooses and whatever comes and goes on the disk: the rows say what a start does, the order of
    /// the choice does not count, nothing that is chosen is lost, and the pipeline takes what the start brings in.
    /// </summary>
    [Fact]
    public void WhatTheChoiceKeeps_AStartBringsIn()
    {
        var met = new ChanceRun.Counts();
        for (int seed = 1; seed <= ChanceRun.Sequences; seed++)
            new ChanceRun(seed, met).Play();

        met.Switches.Should().BeGreaterThan(ChanceRun.Sequences);
        met.Waiting.Should().BeGreaterThan(ChanceRun.Sequences);
        met.CuredByTheDisk.Should().BePositive();
        met.OffAgain.Should().BePositive();
        met.Applied.Should().BeGreaterThan(ChanceRun.Sequences);
        met.Kinds.Should().BeEquivalentTo(
            [ModLeftOut.NotOnDisk, ModLeftOut.Off, ModLeftOut.Refused, ModLeftOut.NeedsAnother]);
    }

    private static ModManifest Manifest(
        string id, bool replaces = false, ModKind kind = ModKind.Regular, string? engine = null,
        string? gives = null, string? asks = null, params ModDependency[] needs)
        => new()
        {
            ApiVersion = engine is null ? null : VersionConstraint.Parse(engine),
            Id = id,
            Name = id,
            Version = "1.0.0",
            Kind = kind,
            Dependencies = needs,
            Capabilities = ManifestCapabilities.Parse(asks is null ? [] : [asks], gives is null ? [] : [gives]),
            Replaces = replaces ? [typeof(ApplyAgainstActiveModsTests.Bridge).FullName!] : [],
        };

    /// <summary>The menu over a disk of manifests, with what the game keeps between two starts.</summary>
    private sealed class Game : IModDiscoverer
    {
        private readonly Dictionary<string, ModManifest> _disk = new();

        internal Game(params string[] switchedOn)
        {
            SwitchedOn = switchedOn;
            Menu = new StartChoiceController(
                this, [Root], () => SwitchedOn, Off.GetValueOrDefault, keep: modIds => SwitchedOn = modIds, forgetOff: modId => Off.Remove(modId));
        }

        internal IModMenu Menu { get; }
        internal IReadOnlyList<string> SwitchedOn { get; private set; }
        internal Dictionary<string, ModOffRecord> Off { get; } = new();
        internal Exception? DiskFailure { get; set; }

        /// <summary>The id that two folders hold; null for none.</summary>
        internal string? ThereTwice { get; init; }

        internal void Put(params ModManifest[] manifests)
        {
            foreach (ModManifest manifest in manifests)
                _disk[manifest.Id] = manifest;
        }

        internal void Apply() => Menu.BeginCommit().Should().BeTrue();

        internal EditableModInfo Row(string modId) => Menu.GetEditableState().Single(row => row.ModId == modId);

        internal IEnumerable<(string ModId, ModChange Change)> Changes()
            => Menu.GetEditableState().Where(row => row.Change != ModChange.None).Select(row => (row.ModId, row.Change));

        internal StartChoice Resolve() => StartChoice.Resolve(Discover(), [Root], SwitchedOn, Off.GetValueOrDefault);

        public ModDiscovery Discover() => DiskFailure is { } failure
            ? throw failure
            : ModDiscovery.Of(_disk.Values.Concat(_disk.Values.Where(manifest => manifest.Id == ThereTwice))
                .Select((manifest, folder) => new DiscoveredModInfo($"{folder}", manifest)).ToList());
    }

    /// <summary>
    /// One sequence of chance over real folders. The rules stand here a second time where they can be put plainly; for
    /// the rest a real pipeline is asked.
    /// </summary>
    private sealed class ChanceRun(int seed, ChanceRun.Counts met)
    {
        internal const int Sequences = 60;
        private const int Steps = 25;

        private static readonly string[] Roots = ["tests.c.a", "tests.t.a"];
        private static readonly string[] Regular = ["tests.c.a", "tests.c.b", "tests.c.c", "tests.c.d", "tests.c.e", "tests.c.f"];
        private static readonly string[] Shared = ["tests.t.a", "tests.t.b"];
        private static readonly string[] All = [.. Regular, .. Shared];
        private static readonly string[] Optional = All.Except(Roots).ToArray();

        private readonly Random _random = new(seed);
        private readonly Dictionary<string, ModOffRecord> _off = new();
        private readonly Dictionary<string, ModManifest> _away = new();
        private readonly List<string> _done = new();
        private IReadOnlyCollection<string> _kept = [];

        private string At => $"seed {seed}, after: {string.Join("; ", _done)}";

        internal void Play()
        {
            // The folders are those of a menu over a scene; its controller is left alone.
            using var disk = new DiskMenu();
            foreach (string modId in All)
                disk.Put(AnyManifest(modId));
            _kept = Optional.Where(_ => _random.Next(2) == 0).ToArray();
            ModChoice choice = Open(disk);
            for (int step = 0; step < Steps; step++)
            {
                switch (_random.Next(10))
                {
                    case < 6:
                        Switch(choice);
                        break;
                    case < 8:
                        choice = TheDiskChanges(disk, choice);
                        break;
                    default:
                        choice = CloseAndOpen(disk, choice);
                        break;
                }
                TheRowsSayWhatAStartDoes(disk, choice);
            }
            ThePipelineTakesIt(disk, Resolve(disk, choice));
        }

        private ModChoice Open(DiskMenu disk)
            => new(new NothingLoaded(), Read(disk), Roots.ToHashSet(), new HashSet<string>(), _kept, _off.GetValueOrDefault);

        private static ModDiscovery Read(DiskMenu disk)
            => new DefaultModDiscoverer(Path.GetDirectoryName(disk.PathOf("any"))!).Discover();

        // In any order, because a set has none.
        private StartChoice Resolve(DiskMenu disk, ModChoice choice)
        {
            IReadOnlyList<string> again = choice.SwitchedOnAgain();
            string[] switchedOn = choice.SwitchedOnByThePlayer().ToArray();
            _random.Shuffle(switchedOn);
            return StartChoice.Resolve(
                Read(disk), Roots, switchedOn, modId => again.Contains(modId) ? null : _off.GetValueOrDefault(modId));
        }

        private void Switch(ModChoice choice)
        {
            IReadOnlyList<string> gone = choice.ChosenButNotOnDisk;
            EditableModInfo[] rows = Rows(choice);
            if (gone.Count > 0 && _random.Next(4) == 0)
            {
                string absent = gone[_random.Next(gone.Count)];
                _done.Add($"take {absent} out, which is gone");
                choice.JudgeSwitch(absent).IsPossible.Should().BeTrue(At);
                choice.Switch(absent);
                choice.ChosenButNotOnDisk.Should().Equal(gone.Except([absent]), At);
                return;
            }

            EditableModInfo row = rows[_random.Next(rows.Length)];
            IReadOnlyList<string> before = choice.SwitchedOnByThePlayer();
            _done.Add($"switch {row.ModId}");
            choice.Switch(row.ModId);
            EditableModInfo[] after = Rows(choice);
            string because = $"{At}: {string.Join(", ", row.Switch.Obstacles)}; others: {string.Join(", ", row.Switch.Others)}";
            if (!row.CanToggle)
            {
                choice.SwitchedOnByThePlayer().Should().Equal(before, because);
                after.Select(mod => mod.IsPendingActive).Should().Equal(rows.Select(mod => mod.IsPendingActive), because);
                return;
            }

            met.Switches++;
            if (row.OffAfterError is not null)
                met.OffAgain++;
            EditableModInfo changed = after.Single(mod => mod.ModId == row.ModId);
            changed.IsPendingActive.Should().Be(!row.IsPendingActive, because);
            changed.LoadObstacles.Should().BeEmpty(because);
            string[] named = [row.ModId, .. row.Switch.Others];
            rows.Where(mod => !mod.IsPendingActive).Select(mod => mod.ModId)
                .Intersect(after.Where(mod => mod.IsPendingActive).Select(mod => mod.ModId))
                .Except(CuredBy(rows, after)).Should().BeSubsetOf(named, because);
            before.Except(choice.SwitchedOnByThePlayer()).Should().BeSubsetOf(named, because);
            rows.Where(StartsIn).Select(mod => mod.ModId).Intersect(before).Except(after.Where(StartsIn).Select(mod => mod.ModId))
                .Should().BeSubsetOf(named, because);
        }

        // What a mod brings along that can start only now was not asked for with this switch, but with its own.
        private static IEnumerable<string> CuredBy(EditableModInfo[] rows, EditableModInfo[] after)
            => rows.Any(mod => mod.LoadObstacles.Count > 0 && StartsIn(after.Single(other => other.ModId == mod.ModId)))
                ? after.Where(mod => mod.IsPendingActive).Select(mod => mod.ModId)
                : [];

        private ModChoice TheDiskChanges(DiskMenu disk, ModChoice choice)
        {
            string modId = All[_random.Next(All.Length)];
            if (_away.Remove(modId, out ModManifest? was))
            {
                _done.Add($"{modId} is back");
                disk.Put(was);
            }
            else if (_random.Next(2) == 0 && !Roots.Contains(modId))
            {
                _done.Add($"{modId} is gone");
                _away.Add(modId, ModLoader.ReadManifestFromDirectory(disk.PathOf(modId)));
                disk.Delete(modId);
            }
            else
            {
                _done.Add($"another {modId}");
                disk.Put(AnyManifest(modId));
            }

            IReadOnlyList<string> switchedOn = choice.SwitchedOnByThePlayer();
            int waiting = Rows(choice).Count(mod => mod.LoadObstacles.Count > 0) + choice.ChosenButNotOnDisk.Count;
            choice.Refresh(Read(disk), afterRefusal: false);
            choice.SwitchedOnByThePlayer().Should().Equal(switchedOn, $"the disk takes nothing out; {At}");
            if (Rows(choice).Count(mod => mod.LoadObstacles.Count > 0) + choice.ChosenButNotOnDisk.Count < waiting)
                met.CuredByTheDisk++;
            return choice;
        }

        // What is applied is what the menu shows when it opens again, and applying that changes nothing.
        private ModChoice CloseAndOpen(DiskMenu disk, ModChoice choice)
        {
            _done.Add("apply");
            _kept = choice.SwitchedOnByThePlayer();
            foreach (string modId in choice.SwitchedOnAgain())
                _off.Remove(modId).Should().BeTrue(At);
            string[] pending = Pending(Rows(choice));

            var menu = new StartChoiceController(
                new DefaultModDiscoverer(Path.GetDirectoryName(disk.PathOf("any"))!), Roots, () => _kept, _off.GetValueOrDefault,
                keep: modIds => modIds.Should().Equal(_kept, At), forgetOff: modId => modId.Should().BeNull($"nothing was switched on; {At}"));
            menu.BeginEditing();
            menu.GetEditableState().Should().OnlyContain(row => row.Change == ModChange.None, At);
            Pending(menu.GetEditableState()).Should().Equal(pending, At);
            menu.ChosenButNotOnDisk.Should().Equal(choice.ChosenButNotOnDisk, At);
            menu.BeginCommit().Should().BeTrue();

            if (_random.Next(2) == 0)
            {
                string modId = Optional[_random.Next(Optional.Length)];
                _done.Add($"{modId} broke");
                _off[modId] = Broke;
            }
            return Open(disk);
        }

        private void TheRowsSayWhatAStartDoes(DiskMenu disk, ModChoice choice)
        {
            StartChoice start = Resolve(disk, choice);
            EditableModInfo[] rows = Rows(choice);
            string because = $"{At}; left out: {string.Join("; ", start.LeftOut)}";
            string[] starting = start.Groups.SelectMany(group => group).Distinct().Order(StringComparer.Ordinal).ToArray();

            rows.Where(row => StartsIn(row) && !row.IsRoot).Select(row => row.ModId).Should().Equal(starting, because);
            start.WillStart.Should().Be(rows.Count(StartsIn), because);
            start.CameAlong.Should().Equal(starting.Except(choice.SwitchedOnByThePlayer()), because);
            starting.Except(start.CameAlong).Concat(start.LeftOut.Select(mod => mod.ModId))
                .Should().BeEquivalentTo(choice.SwitchedOnByThePlayer(), because);
            rows.Where(row => row.LoadObstacles.Count > 0).Select(row => row.ModId).Concat(choice.ChosenButNotOnDisk)
                .Should().BeEquivalentTo(start.LeftOut.Where(mod => mod.Kind != ModLeftOut.Off).Select(mod => mod.ModId), because);
            met.Waiting += rows.Count(row => row.LoadObstacles.Count > 0);
            met.Kinds.UnionWith(start.LeftOut.Select(mod => mod.Kind));
            NothingIsLeftOutForNothing(disk, start, because);
        }

        // A mod that is left out has a reason that can be named without the rules of the choice: it cannot be added with
        // all that it requires, or it and others that are left out exclude each other.
        private void NothingIsLeftOutForNothing(DiskMenu disk, StartChoice start, string because)
        {
            Dictionary<string, ModManifest> onDisk = Read(disk).Mods.ToDictionary(mod => mod.Manifest.Id, mod => mod.Manifest);
            Dictionary<string, ModManifest> roots = Roots.ToDictionary(modId => modId, modId => onDisk[modId]);
            string[] starting = start.Groups.SelectMany(group => group).Distinct().ToArray();
            foreach (ModLeftOut mod in start.LeftOut)
            {
                if (mod.Kind == ModLeftOut.NotOnDisk)
                {
                    onDisk.Should().NotContainKey(mod.ModId, because);
                    continue;
                }
                if (mod.Kind == ModLeftOut.Off)
                    continue;
                HashSet<string> with = WithAllThatIsRequired([.. starting, mod.ModId]);
                bool isWhole = with.All(modId => onDisk.ContainsKey(modId) && (starting.Contains(modId) || !_off.ContainsKey(modId)));
                if (!isWhole || Judge(with).Count > 0)
                    continue;
                IEnumerable<string> rivals = start.LeftOut.Select(other => other.ModId)
                    .Where(other => other != mod.ModId && Judge(WithAllThatIsRequired([.. starting, other]))
                        .All(error => IsBetweenMods(error) || error.Kind == ValidationErrorKind.MissingCapability));
                Judge(WithAllThatIsRequired([.. with, .. rivals])).Any(IsBetweenMods).Should().BeTrue($"{mod} could start; {because}");
            }

            static bool IsBetweenMods(ValidationError error)
                => error.Kind is ValidationErrorKind.CyclicDependency or ValidationErrorKind.BridgeReplacementConflict
                    || error is { Kind: ValidationErrorKind.IncompatibleVersion, ConflictingModId: not null };

            List<ValidationError> Judge(HashSet<string> modIds) => ManifestRules.Judge(
                modIds.Where(onDisk.ContainsKey).ToDictionary(modId => modId, modId => onDisk[modId]), roots, new KernelCapabilityRegistry());

            HashSet<string> WithAllThatIsRequired(HashSet<string> modIds)
            {
                while (modIds.SelectMany(RequiredBy).FirstOrDefault(modId => !modIds.Contains(modId) && !roots.ContainsKey(modId)) is { } needed)
                    modIds.Add(needed);
                return modIds;
            }

            IEnumerable<string> RequiredBy(string modId) => onDisk.TryGetValue(modId, out ModManifest? manifest)
                ? manifest.Dependencies.Where(needed => !needed.IsOptional).Select(needed => needed.ModId)
                : [];
        }

        // As a scene starts: the root mods first, then the others; and each group by itself.
        private void ThePipelineTakesIt(DiskMenu disk, StartChoice start)
        {
            IReadOnlyList<string>[] batches =
                [start.Groups.SelectMany(group => group).Distinct().ToArray(), .. start.Groups];
            foreach (IReadOnlyList<string> batch in batches.Where(batch => batch.Count > 0))
            {
                using var engine = new ApplyHarness();
                PipelineResult roots = engine.Apply(Roots.Select(disk.PathOf).ToArray());
                roots.Success.Should().BeTrue($"{At}: {ApplyHarness.Describe(roots)}");
                PipelineResult result = engine.Apply(batch.Select(disk.PathOf).ToArray());
                result.Success.Should().BeTrue($"{At}: {ApplyHarness.Describe(result)}");
                met.Applied++;
            }
        }

        private static EditableModInfo[] Rows(ModChoice choice)
            => choice.Rows(_ => null, _ => false).OrderBy(row => row.ModId, StringComparer.Ordinal).ToArray();

        private static string[] Pending(IEnumerable<EditableModInfo> rows)
            => rows.Where(row => row.IsPendingActive).Select(row => row.ModId).Order(StringComparer.Ordinal).ToArray();

        private static bool StartsIn(EditableModInfo row) => row.IsPendingActive && row.LoadObstacles.Count == 0;

        // The root mods go together by themselves, whatever is written: they require nothing.
        private ModManifest AnyManifest(string modId)
        {
            bool isShared = Shared.Contains(modId), isRoot = Roots.Contains(modId);
            var needs = new List<ModDependency>();
            foreach (string other in All.Where(other => other != modId && _random.Next(100) < 25))
            {
                VersionConstraint? version =
                    _random.Next(100) < 25 ? VersionConstraint.Parse(_random.Next(2) == 0 ? "^1.0.0" : "^2.0.0") : null;
                if (!isRoot || !Roots.Contains(other))
                    needs.Add(new ModDependency(other, version, IsOptional: isRoot || _random.Next(2) == 0));
            }
            string[] required = isRoot || isShared ? [] : needs.Where(needed => Regular.Contains(needed.ModId) && _random.Next(3) == 0)
                .Select(needed => OwnOf(needed.ModId)).Concat(_random.Next(4) == 0 ? [Capability] : []).ToArray();
            string[] provided = isShared ? [] : _random.Next(3) == 0 ? [OwnOf(modId), Capability] : [OwnOf(modId)];
            return new ModManifest
            {
                Id = modId,
                Name = modId,
                Version = _random.Next(3) == 0 ? "2.0.0" : "1.0.0",
                Kind = isShared ? ModKind.Shared : ModKind.Regular,
                HotReload = _random.Next(2) == 0,
                ApiVersion = !isRoot && _random.Next(12) == 0 ? VersionConstraint.Parse("^99.0.0") : null,
                Replaces = !isShared && _random.Next(5) == 0 ? [typeof(ApplyAgainstActiveModsTests.Bridge).FullName!] : [],
                Dependencies = needs,
                Capabilities = ManifestCapabilities.Parse(required, provided),
            };
        }

        private static string OwnOf(string modId) => $"mod.{modId}.publish:Some.Event";

        /// <summary>What the sequences have met, so that a run in which nothing happens does not pass.</summary>
        internal sealed class Counts
        {
            internal int Switches { get; set; }
            internal int Waiting { get; set; }
            internal int CuredByTheDisk { get; set; }
            internal int OffAgain { get; set; }
            internal int Applied { get; set; }
            internal HashSet<string> Kinds { get; } = new();
        }
    }
}
