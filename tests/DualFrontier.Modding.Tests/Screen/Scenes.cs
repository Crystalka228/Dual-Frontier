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

namespace DualFrontier.Modding.Tests.Screen;

/// <summary>Every state the menu can be in, by name, each reached as a player reaches it.</summary>
internal static class Scenes
{
    internal const string Weather = "dualfrontier.weather";
    internal const string Contracts = "dualfrontier.weather.contracts";
    internal const string Broken = "dualfrontier.example";
    internal const string World = "dualfrontier.vanilla.world";
    internal const string Base = "dualfrontier.vanilla.core";

    internal const string LongText =
        "Mod 'dualfrontier.example' read component 'DualFrontier.Components.ManaComponent' in system " +
        "'DualFrontier.Mod.Example.ExampleSystem' without a declaration. Declare it in [SystemAccess] of the system, or " +
        "do not touch it. -- caused by System.Collections.Generic.KeyNotFoundException: The given key " +
        "'DualFrontier.Components.ManaComponent' was not present in the dictionary of the declared accesses of the system, " +
        "which holds DualFrontier.Mod.Example.ExampleComponent, DualFrontier.Components.HealthComponent and " +
        "DualFrontier.Components.PositionComponent -- and 3 more";

    private static readonly string[] Parts = ["World", "Pawn", "Inventory", "Combat", "Magic", "Scenario"];

    internal static IReadOnlyDictionary<string, Func<Language, ScreenHarness>> All { get; } =
        new Dictionary<string, Func<Language, ScreenHarness>>
        {
            ["shipped-game"] = language => Open(new ScreenHarness(Game(), language)),
            ["switched-on-with-another"] = language => Open(new ScreenHarness(Game(), language)).GoTo(Weather).Press(Key.Space),
            ["at-fault"] = language => Open(new ScreenHarness(WithAFault(Game(), "deliberate fault"), language)),
            ["mockup"] = Mockup,
            ["long-texts"] = LongTexts,
            ["waiting-for-the-tick"] = language =>
                Open(new ScreenHarness(new MenuHarness(new NeverStill()), language)),
            ["no-mods"] = language => Open(new ScreenHarness(new MenuHarness(), language)),
            ["disk-failure"] = language => Open(new ScreenHarness(
                new MenuHarness { DiskFailure = new UnauthorizedAccessException("Access to the path '/games/dual-frontier/mods' is denied.") },
                language)),
            ["part-of-the-game"] = language => Open(new ScreenHarness(Game(), language)).GoTo(World),
            ["shared-base"] = language => Open(new ScreenHarness(Game(), language)).GoTo(Base),
            ["question-about-others"] = Question,
            ["commit"] = Commit,
            ["refused"] = Refused,
            ["refused-after-a-drain"] = RefusedAfterADrain,
            ["refused-beside-a-take-out"] = RefusedBesideATakeOut,
            ["left-after-a-refusal"] = language => RefusedAfterADrain(language).Press(Key.Escape).Frame(),
            ["many-mods"] = language => Many(language).Press(Key.End),
            ["broken-folders"] = BrokenFolders,
            ["buttons-have-the-focus"] = language =>
                Open(new ScreenHarness(Game(), language)).GoTo(Weather).Press(Key.Space).Press(Key.Tab),
            ["obstacles"] = Obstacles,
            ["many-absent-mods"] = ManyAbsentMods,
            ["locked-at-fault"] = LockedAtFault,
            ["result-of-a-commit"] = language =>
                Open(new ScreenHarness(Game(), language)).GoTo(Weather).Press(Key.Space).Press(Key.Enter).FinishCommit(),
            ["result-with-a-remark"] = ResultWithARemark,
            ["marked-for-restart"] = MarkedForRestart,
            ["new-version"] = NewVersion,
            ["question-about-restart"] = QuestionAboutRestart,
            ["question-about-restart-that-turns-on"] = QuestionAboutRestartThatTurnsOn,
            ["chosen-and-forbidden-since"] = ChosenAndForbiddenSince,
            ["refused-reload"] = language => RefusedReload(
                language, _ => throw new InvalidOperationException("the file beds.json has no entry for 'bed.double'")),
            ["refused-reload-after-a-start"] = language => RefusedReload(
                language, api => api.RegisterWorldSeeder(_ => throw new InvalidOperationException("the world has no bed yet"))),
            ["refused-after-a-start"] = RefusedAfterAStart,
            ["restart-held-by-another"] = RestartHeldByAnother,
            ["described"] = Described,
            ["mark-of-a-fault"] = language => new ScreenHarness(WithAFault(Game(), "deliberate fault"), language).Frame(),
            ["mark-of-several-faults"] = language =>
            {
                MenuHarness mods = WithAFault(Game(), "deliberate fault");
                mods.Fault(World);
                return new ScreenHarness(mods, language).Frame();
            },
        };

    /// <summary>The mods the game is shipped with, and an example that runs.</summary>
    internal static MenuHarness Game(bool withExample = true)
    {
        string[] roots = [Base, .. Parts.Select(IdOfPart)];
        var mods = new MenuHarness(roots);
        List<ModManifest> active = [Manifest(Base, "Vanilla Core", hotReload: false, kind: ModKind.Shared)];
        foreach (string part in Parts)
        {
            active.Add(Manifest(
                IdOfPart(part), "Vanilla " + part, hotReload: false,
                needs: part == "Scenario" ? [] : [ModDependency.Required(Base, VersionConstraint.Parse("^0.1.0"))]));
        }
        if (withExample)
            active.Add(Manifest(Broken, "Example Mod"));
        mods.Start([.. active]);
        mods.Put(Manifest(Contracts, "Weather Contracts"));
        mods.Put(Manifest(Weather, "Weather", needs: ModDependency.Required(Contracts, VersionConstraint.Parse("^0.1.0"))));
        return mods;
    }

    private static string IdOfPart(string part) => "dualfrontier.vanilla." + part.ToLowerInvariant();

    internal static ModManifest Manifest(
        string id, string name, bool hotReload = true, string version = "0.1.0", ModKind kind = ModKind.Regular, string author = "Dual Frontier Team",
        ModDescription? description = null, params ModDependency[] needs)
        => new()
        {
            Id = id, Name = name, Version = version, HotReload = hotReload, Author = author, Dependencies = needs,
            Description = description ?? ModDescription.None,
            // Code of memory is that of a regular mod, and the harness has no other. What the menu says of a shared one
            // is tested over the real ones.
            Kind = ModKind.Regular,
        };

    internal static ScreenHarness Open(ScreenHarness screen) => screen.Press(Key.F10).Frame();

    /// <summary>The manifest of a library, which the harness itself never loads as one.</summary>
    internal static ModManifest Library(string id, string name)
        => new() { Id = id, Name = name, Version = "0.1.0", Kind = ModKind.Shared };

    /// <summary>A description in both languages of the menu.</summary>
    internal static ModDescription Described(string english, string russian) => new()
    {
        ByLanguage = new Dictionary<string, string> { ["en"] = english, ["ru"] = russian },
    };

    /// <summary>
    /// The shipped game with an example whose assembly on the disk is another than the one that runs: the menu has
    /// looked at it twice, as it does in two seconds.
    /// </summary>
    internal static ScreenHarness NewVersion(Language language)
    {
        MenuHarness mods = Game(withExample: false);
        var stamp = new ModFileStamp("example.dll", "loaded", "mod.manifest.json", "manifest");
        mods.Engine.Loader.RegisterLoaded(new LoadedMod(
            Broken, Manifest(Broken, "Example Mod"), new Quiet(), new ModLoadContext(Broken), Array.Empty<Type>())
        {
            Files = stamp,
        });
        mods.Engine.Apply(Broken).Success.Should().BeTrue();
        var files = new DiskVersionsTests.FakeFiles();
        files.Put(stamp.AssemblyPath, "rebuilt");
        files.Put(stamp.ManifestPath, stamp.ManifestHash);

        mods.Controller.BeginEditing();
        List<DiscoveredModInfo> disk =
            [.. mods.Controller.GetEditableState().Select(row => new DiscoveredModInfo(row.ModId, row.Manifest))];
        mods.Controller.Cancel();
        var clock = new DiskVersionsTests.ManualClock();
        var controller = new ModMenuController(
            mods.Engine.Pipeline, new Listed(disk), rootMods: [Base, .. Parts.Select(IdOfPart)], clock: clock, files: files);

        ScreenHarness screen = Open(new ScreenHarness(mods, language, controller: controller));
        for (int look = 0; look < 2; look++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            screen.Frame();
        }
        return screen.GoTo(Broken);
    }

    private static ScreenHarness MarkedForRestart(Language language)
        => Open(new ScreenHarness(Game(), language)).GoTo(Broken).Press(Key.R);

    private static ScreenHarness QuestionAboutRestart(Language language)
    {
        MenuHarness mods = Game();
        mods.Start(
            Manifest("tests.beds", "Beds and Chairs"),
            Manifest("tests.user", "A Mod for More Beds", needs: ModDependency.Required("tests.beds")));
        return Open(new ScreenHarness(mods, language)).GoTo("tests.beds").Press(Key.R);
    }

    // The new version needs a mod that is off, and another one that runs uses the beds.
    private static ScreenHarness QuestionAboutRestartThatTurnsOn(Language language)
    {
        var disk = new DiskMenu();
        disk.Start(
            Manifest("tests.beds", "Beds"),
            Manifest("tests.user", "Sleepers", needs: ModDependency.Required("tests.beds")));
        disk.Put(Manifest("tests.wood", "Wood"));
        disk.Put(Manifest("tests.beds", "Beds", version: "0.2.0", needs: ModDependency.Required("tests.wood")));
        return Open(ScreenHarness.Over(disk, language)).GoTo("tests.beds").Press(Key.R);
    }

    // The author has built again behind the mark, and the menu has seen it.
    private static ScreenHarness ChosenAndForbiddenSince(Language language)
    {
        var disk = new DiskMenu();
        disk.Start(Manifest("tests.beds", "Beds and Chairs"));
        ScreenHarness screen = Open(ScreenHarness.Over(disk, language)).GoTo("tests.beds").Press(Key.R);
        disk.Put(Manifest("tests.beds", "Beds and Chairs", version: "0.2.0", needs: ModDependency.Required("tests.wood")));
        disk.Rounds(2);
        return screen.Frame();
    }

    // The example runs, its new version on the disk does not get as far as the old one.
    private static ScreenHarness RefusedReload(Language language, Action<IModApi> newVersion)
    {
        MenuHarness mods = Game();
        mods.PutVersion(Manifest(Broken, "Example Mod"), newVersion);
        return Open(new ScreenHarness(mods, language)).GoTo(Broken).Press(Key.R).Press(Key.Enter).FinishCommit();
    }

    // The mod that is turned on starts, and breaks when it adds its own to the world.
    private static ScreenHarness RefusedAfterAStart(Language language)
    {
        MenuHarness mods = Game();
        mods.Put(
            Manifest("tests.bad", "Better Beds"),
            api => api.RegisterWorldSeeder(_ => throw new InvalidOperationException("the world has no bed yet")));
        return Open(new ScreenHarness(mods, language)).GoTo("tests.bad").Press(Key.Space).Press(Key.Enter).FinishCommit();
    }

    // The mod that uses the beds may not restart, so they may not either.
    private static ScreenHarness RestartHeldByAnother(Language language)
    {
        MenuHarness mods = Game();
        mods.Start(
            Manifest("tests.beds", "Beds"),
            Manifest("tests.user", "Sleepers", hotReload: false, needs: ModDependency.Required("tests.beds")));
        return Open(new ScreenHarness(mods, language)).GoTo("tests.beds").Press(Key.R);
    }

    private static ScreenHarness Described(Language language)
    {
        const string English = "It brings beds, chairs and tables into the scene, and pawns sleep and sit on them. ";
        const string Russian = "Он добавляет на сцену кровати, стулья и столы, а пешки спят и сидят на них. ";
        MenuHarness mods = Game();
        mods.Put(Manifest(
            "tests.described", "Beds and Chairs",
            description: Described(string.Concat(Enumerable.Repeat(English, 6)), string.Concat(Enumerable.Repeat(Russian, 6))),
            needs:
            [
                ModDependency.Required("tests.nowhere"), ModDependency.Required(Contracts, VersionConstraint.Parse("^1.2.0")),
            ]));
        return Open(new ScreenHarness(mods, language)).GoTo("tests.described");
    }

    internal static MenuHarness WithAFault(MenuHarness mods, string text, int times = 1)
    {
        for (int i = 0; i < times; i++)
        {
            mods.Engine.Faults.ReportFault(new ModFaultReport(
                Broken, "DualFrontier.Mod.Example.ExampleSystem", ModActivity.Update, EventType: null,
                "DualFrontier.Core.ECS.CapabilityViolationException", text));
        }
        return mods;
    }

    private static ScreenHarness Mockup(Language language)
    {
        var screen = new ScreenHarness(
            WithAFault(Game(), "It reads component ManaComponent and does not declare it.", times: 37), language);
        return Open(screen).GoTo(Weather).Press(Key.Space).GoTo(Broken);
    }

    private static ScreenHarness LongTexts(Language language)
    {
        const string Long = "tests.a.mod.with.an.id.that.is.much.longer.than.any.row.of.the.list.can.ever.show";
        MenuHarness mods = Game();
        ModManifest manifest = Manifest(
            Long, "A Mod Whose Name Is Much Longer than Any Row of the List Can Ever Show to a Player", version: "10.20.30",
            author: "The Very Long Named Association of Authors of Mods for Colony Simulators and Similar Games",
            needs: [ModDependency.Required(Contracts), ModDependency.Required(Weather), ModDependency.Optional("tests.not.there")]);
        mods.Put(manifest);
        mods.Engine.Faults.ReportFault(new ModFaultReport(
            Broken, "DualFrontier.Mod.Example.ASystemWithAnUnusuallyLongNameThatHardlyFitsInOneLine", ModActivity.EventHandler,
            "DualFrontier.Events.AnEventWithAnUnusuallyLongName", "System.InvalidOperationException", LongText));
        return Open(new ScreenHarness(mods, language)).GoTo(Long).Press(Key.Space).GoTo(Broken);
    }

    private static ScreenHarness Question(Language language)
    {
        ScreenHarness screen = Open(new ScreenHarness(Game(), language));
        return screen.GoTo(Weather).Press(Key.Space).GoTo(Contracts).Press(Key.Space);
    }

    private static ScreenHarness Commit(Language language)
    {
        ScreenHarness screen = Open(new ScreenHarness(Game(), language));
        screen.GoTo(Broken).Press(Key.Space).GoTo(Weather).Press(Key.Space).Press(Key.Enter);
        while (screen.Mods.Controller.Progress is { Done: 0 })
            screen.Frame();
        return screen;
    }

    private static ScreenHarness Refused(Language language)
        => Open(new ScreenHarness(WithOneThatBreaks(Game()), language))
            .GoTo("tests.bad").Press(Key.Space).Press(Key.Enter).FinishCommit();

    // The mod at fault leaves before the other one breaks while it starts.
    private static ScreenHarness RefusedAfterADrain(Language language)
        => Open(new ScreenHarness(WithOneThatBreaks(WithAFault(Game(), "deliberate fault")), language))
            .GoTo("tests.bad").Press(Key.Space).Press(Key.Enter).FinishCommit();

    // The mod that is taken out waits for the commit, which does not come.
    private static ScreenHarness RefusedBesideATakeOut(Language language)
        => Open(new ScreenHarness(WithOneThatBreaks(Game()), language))
            .GoTo(Broken).Press(Key.Space).GoTo("tests.bad").Press(Key.Space).Press(Key.Enter).FinishCommit();

    private static MenuHarness WithOneThatBreaks(MenuHarness mods)
    {
        mods.Put(
            Manifest("tests.bad", "Better Beds"),
            _ => throw new InvalidOperationException("the file beds.json has no entry for 'bed.double'"));
        return mods;
    }

    private static ScreenHarness ManyAbsentMods(Language language)
    {
        MenuHarness mods = Game();
        mods.PutManifest(Manifest(
            "tests.needy", "Big Collection",
            needs: [.. Enumerable.Range(1, 6).Select(i => ModDependency.Required("author.library.number" + i))]));
        return Open(new ScreenHarness(mods, language)).GoTo("tests.needy").Press(Key.Space);
    }

    private static ScreenHarness LockedAtFault(Language language)
    {
        const string Locked = "tests.locked";
        MenuHarness mods = Game();
        mods.Start(
            Manifest(Locked, "Beds and Chairs", hotReload: false),
            Manifest("tests.user", "A Mod for More Beds", needs: ModDependency.Required(Locked)));
        mods.Engine.Faults.ReportFault(new ModFaultReport(
            Locked, "Some.Beds.BedSystem", ModActivity.EventHandler, "Some.Events.PawnSleepsEvent", "System.InvalidOperationException",
            LongText));
        return Open(new ScreenHarness(mods, language)).GoTo(Locked);
    }

    internal static ScreenHarness Many(Language language)
    {
        MenuHarness mods = Game();
        for (int i = 1; i <= 30; i++)
            mods.PutManifest(Manifest($"tests.many.m{i:00}", $"Mod {i:00}"));
        return Open(new ScreenHarness(mods, language));
    }

    private static ScreenHarness BrokenFolders(Language language)
    {
        MenuHarness mods = Game();
        string folder = Path.Combine("games", "mods");
        mods.PutUnreadable(
            Path.Combine(folder, "BetterBeds"),
            "System.Text.Json.JsonException: '}' is an invalid start of a value. Path: $.version | LineNumber: 4 | BytePositionInLine: 0.");
        mods.PutRepeated("tests.twice", Path.Combine(folder, "Twice"), Path.Combine(folder, "Twice (copy)"));
        ScreenHarness screen = Open(new ScreenHarness(mods, language));
        return screen.Press(Key.Down).Press(Key.Down).Press(Key.Down);
    }

    private static ScreenHarness Obstacles(Language language)
    {
        MenuHarness mods = Game();
        mods.Put(Manifest(
            "tests.needy", "Needy Mod",
            needs:
            [
                ModDependency.Required("tests.nowhere"), ModDependency.Required(Contracts, VersionConstraint.Parse("^1.2.0")),
            ]));
        return Open(new ScreenHarness(mods, language)).GoTo("tests.needy").Press(Key.Space);
    }

    private static ScreenHarness ResultWithARemark(Language language)
    {
        MenuHarness mods = Game();
        mods.Put(Manifest("tests.optional", "Autumn", needs: ModDependency.Optional("tests.harvest")));
        return Open(new ScreenHarness(mods, language))
            .GoTo("tests.optional").Press(Key.Space).GoTo(Broken).Press(Key.Space).Press(Key.Enter).FinishCommit();
    }

    private sealed class Quiet : IMod
    {
        public void Initialize(IModApi api)
        {
        }

        public void Unload()
        {
        }
    }

    /// <summary>A disk that holds the listed mods.</summary>
    private sealed class Listed(IReadOnlyList<DiscoveredModInfo> mods) : IModDiscoverer
    {
        public ModDiscovery Discover() => ModDiscovery.Of(mods, []);
    }

    private sealed class NeverStill : ISimulationHold
    {
        public bool IsStill => false;

        public void Take()
        {
        }

        public void Release()
        {
        }
    }
}
