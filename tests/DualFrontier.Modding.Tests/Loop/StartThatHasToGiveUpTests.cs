using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Threading;
using AwesomeAssertions;
using DualFrontier.Application.Bridge;
using DualFrontier.Application.Loop;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Diagnostics;
using DualFrontier.Modding.Tests.Menu;
using DualFrontier.Modding.Tests.Pipeline;
using Xunit;

namespace DualFrontier.Modding.Tests.Loop;

/// <summary>
/// A start that has to give up a batch or a whole session on the way. It ends, the one at fault is refused and no
/// other, and what the tries left behind is told.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class StartThatHasToGiveUpTests : IDisposable
{
    private const string One = ScenesOnDisk.GoodOne;
    private const string Two = ScenesOnDisk.GoodTwo;
    private const string Bad = "tests.chosen.bad";
    private const string Listener = "tests.root.listener";
    private const string Circle = "tests.chosen.circle";

    private static readonly List<object> Kept = new();

    private readonly ScenesOnDisk _game = new();
    private readonly PresentationBridge _bridge = new();

    // Of the sessions that were given up; the one that a test holds is still open when it asks.
    private int _closed;

    public StartThatHasToGiveUpTests()
    {
        _game.CopyTheWeather();
        WriteAGood(One);
        WriteAGood(Two);
        KeepsItself.Times = 0;
        ListenerThatThrowsLater.CallsThatAreFine = 0;
    }

    public void Dispose()
    {
        Kept.Clear();
        ActsWhenItIsMade.Act = null;
        _game.Dispose();
    }

    /// <summary>The folder of a mod is exchanged between the look at the disk and the load.</summary>
    [Fact]
    public void AFolderThatHoldsAnotherModByNow_IsRefused_AndTheStartEnds()
    {
        const string Other = "tests.good.other";
        string manifest = Path.Combine(_game.PathOf(One), TestManifest.FileName);

        using EngineSession session = _game.Start(
            _bridge, [One, Two],
            offRecordOf: _ =>
            {
                TestManifest.Write(_game.PathOf(One), Other, entryAssembly: One + ".dll");
                return null;
            },
            hooks: CountTheClosed());

        File.ReadAllText(manifest).Should().Contain(Other, "the test has exchanged it");
        ScenesOnDisk.RunningIn(session).Should().Equal(Two);
        ModLeftOut left = session.Start.LeftOut.Should().ContainSingle().Subject;
        (left.ModId, left.Kind).Should().Be((One, ModLeftOut.Refused));
        _closed.Should().Be(1, "what came in instead was nobody's choice");
    }

    /// <summary>
    /// The others see the exchange as a mod that they lack, or as one that has their id. Neither is their fault.
    /// </summary>
    [Theory]
    [InlineData("another regular mod")]
    [InlineData("another shared mod")]
    [InlineData("a copy of a mod beside it")]
    public void AFolderThatHoldsAnotherModByNow_CostsNoOtherMod(string whatItHolds)
    {
        const string Needs = "tests.chosen.needsone";
        bool isShared = whatItHolds == "another shared mod";
        string other = whatItHolds == "a copy of a mod beside it" ? Two : "tests.good.other";
        if (isShared)
        {
            TestManifest.Write(_game.PathOf(One), One, kind: "shared");
            new WrittenAssembly(One).SaveTo(_game.PathOf(One));
        }
        _game.Write(Needs, typeof(ScenesOnDisk.QuietEntry), [typeof(ScenesOnDisk.BusySystem)], needs: One);

        using EngineSession session = _game.Start(
            _bridge, isShared ? [Needs, Two] : [One, Needs, Two],
            offRecordOf: _ =>
            {
                if (isShared)
                    TestManifest.Write(_game.PathOf(One), other, kind: "shared", more: $"\"entryAssembly\": \"{One}.dll\"");
                else
                    TestManifest.Write(_game.PathOf(One), other, entryAssembly: One + ".dll");
                return null;
            },
            hooks: CountTheClosed());

        ScenesOnDisk.RunningIn(session).Should().Equal(Two);
        KindsOf(session).Should().Equal((Needs, ModLeftOut.NeedsAnother), (One, ModLeftOut.Refused));
        _closed.Should().Be(1);
    }

    /// <summary>The manifests of a batch are read before its first mod is loaded, and each one again at its load.</summary>
    [Fact]
    public void AFolderThatIsExchangedBetweenTheCheckAndTheLoad_IsRefused()
    {
        const string First = "tests.chosen.first";
        _game.Write(First, typeof(ActsWhenItIsMade), typeof(ScenesOnDisk.BusySystem));
        _game.Write(Bad, typeof(ScenesOnDisk.QuietEntry), [typeof(ScenesOnDisk.BusySystem)], needs: First);
        ActsWhenItIsMade.Act = () => TestManifest.Write(_game.PathOf(Bad), "tests.good.other", entryAssembly: Bad + ".dll");

        using EngineSession session = _game.Start(_bridge, [Bad, First], hooks: CountTheClosed());

        AssertOnlyRefused(session, Bad);
        ScenesOnDisk.RunningIn(session).Should().Equal(First);
        _closed.Should().Be(1);
    }

    /// <summary>The refused mod had sent something at which a part of the scene broke.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARootModThatBreaksOnARefusedMod_IsWellInTheSceneThatStarts(bool isNamedByItsError)
    {
        WriteAListener(Listener, typeof(StartWithChosenModsTests.ListenerThatThrows));
        WriteASenderThatIsRefused(Bad, isNamedByItsError);

        using EngineSession session = _game.Start(
            _bridge, [Bad, One, Two], rootMods: [WeatherOnDisk.Contracts, Listener]);

        AssertOnlyRefused(session, Bad);
        ScenesOnDisk.RunningIn(session).Should().BeEquivalentTo(Listener, One, Two, WeatherOnDisk.Contracts);
    }

    /// <summary>One by one, the mod before the one that is refused is running when the part of the scene breaks.</summary>
    [Fact]
    public void ARootModThatBreaksOnARefusedMod_IsNotHeldAgainstTheModBefore()
    {
        ListenerThatThrowsLater.CallsThatAreFine = 1;
        WriteAListener(Listener, typeof(ListenerThatThrowsLater));
        WriteASenderThatIsRefused("tests.good.p", isNamedByItsError: false);

        using EngineSession session = _game.Start(
            _bridge, [One, "tests.good.p", Two], rootMods: [WeatherOnDisk.Contracts, Listener]);

        AssertOnlyRefused(session, "tests.good.p");
        ScenesOnDisk.RunningIn(session).Should().BeEquivalentTo(Listener, One, Two, WeatherOnDisk.Contracts);
    }

    /// <summary>
    /// What came along with the mod that broke a part of the scene is not at fault, and the player never chose it.
    /// </summary>
    [Fact]
    public void ARootModThatBreaksOnAGroup_IsHeldAgainstTheModThatWasSwitchedOn()
    {
        const string Sender = "tests.chosen.a.sender";
        WriteAListener(Listener, typeof(StartWithChosenModsTests.ListenerThatThrows));
        _game.Write(
            Sender, typeof(StartWithChosenModsTests.SenderAtItsStart), [], needs: null,
            more: $"\"dependencies\": [{{ \"id\": \"{WeatherOnDisk.Contracts}\" }}, {{ \"id\": \"{One}\" }}], " +
                StartWithChosenModsTests.Capability("publish"));
        WriteACircle(Circle);

        using EngineSession session = _game.Start(
            _bridge, [Sender, Circle, Two], rootMods: [WeatherOnDisk.Contracts, Listener]);

        AssertOnlyRefused(session, Sender, Circle);
        ScenesOnDisk.RunningIn(session).Should().BeEquivalentTo(Listener, Two, WeatherOnDisk.Contracts);
    }

    [Fact]
    public void AChosenModAndARootModThatBreakTogether_LeaveAHealthyScene()
    {
        const string Sender = "tests.chosen.sender";
        WriteAListener(Listener, typeof(StartWithChosenModsTests.ListenerThatThrows));
        WriteAListener(Bad, typeof(StartWithChosenModsTests.ListenerThatThrows));
        _game.Write(
            Sender, typeof(StartWithChosenModsTests.SenderAtItsStart), [], needs: WeatherOnDisk.Contracts,
            more: StartWithChosenModsTests.Capability("publish"));
        WriteACircle(Circle);

        using EngineSession session = _game.Start(
            _bridge, [Bad, Circle, Sender, Two], rootMods: [WeatherOnDisk.Contracts, Listener]);

        AssertOnlyRefused(session, Bad, Circle, Sender);
        ScenesOnDisk.RunningIn(session).Should().BeEquivalentTo(Listener, Two, WeatherOnDisk.Contracts);
    }

    /// <summary>
    /// The types of the mod do not load because the library it can do without is broken. It is well without it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AModWhoseOptionalLibraryIsBroken_RunsWithoutIt(bool isTheLibraryTried)
    {
        const string Library = "tests.lib.broken";
        const string Needs = "tests.chosen.needslibrary";
        TestManifest.Write(_game.PathOf(Library), Library, kind: "shared");
        TestManifest.Write(_game.PathOf(Bad), Bad, more: Optional(Library));
        new WrittenAssembly(Bad).WithEntryPoint(Bad + ".Entry")
            .WithReadableComponent(Bad + ".Reads", WrittenAssembly.InterfaceOfAnAbsentAssembly(Library))
            .SaveTo(_game.PathOf(Bad));
        _game.Write(Needs, typeof(ScenesOnDisk.QuietEntry), [typeof(ScenesOnDisk.BusySystem)], needs: Library);

        using EngineSession session = _game.Start(_bridge, isTheLibraryTried ? [Bad, Needs] : [Bad]);

        ScenesOnDisk.RunningIn(session).Should().Equal(Bad);
        KindsOf(session).Should().Equal(isTheLibraryTried
            ? [(Needs, ModLeftOut.NeedsAnother), (Library, ModLeftOut.Refused)]
            : []);
    }

    /// <summary>The one that builds on the other writes what that writes already.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConflictWithTheModItBuildsOn_IsHeldAgainstTheOneThatCameLater(bool isOptional)
    {
        const string Base = "tests.chosen.base";
        const string Intruder = "tests.chosen.intruder";
        const string User = "tests.chosen.user";
        Type[] writes = [typeof(StartWithChosenModsTests.WritesTheHen)];
        _game.Write(Base, typeof(ScenesOnDisk.QuietEntry), writes);
        _game.Write(
            Intruder, typeof(ScenesOnDisk.QuietEntry), writes,
            needs: isOptional ? null : Base, more: isOptional ? Optional(Base) : "");
        _game.Write(User, typeof(ScenesOnDisk.QuietEntry), [typeof(ScenesOnDisk.BusySystem)], needs: Base);

        using EngineSession session = _game.Start(_bridge, [Base, Intruder, User]);

        KindsOf(session).Should().Equal((Intruder, ModLeftOut.Refused));
        ScenesOnDisk.RunningIn(session).Should().BeEquivalentTo(Base, User);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConflictWithAModThatCannotRunAnyway_CostsNothing(bool isBrokenInWhatItNeeds)
    {
        const string Good = "tests.chosen.good";
        const string Rival = "tests.chosen.rival";
        const string Broken = "\"replaces\": [\"No.Such.System\"]";
        Type[] writes = [typeof(StartWithChosenModsTests.WritesTheHen)];
        _game.Write(Good, typeof(ScenesOnDisk.QuietEntry), writes);
        if (isBrokenInWhatItNeeds)
        {
            _game.Write(Bad, typeof(ScenesOnDisk.QuietEntry), [typeof(ScenesOnDisk.BusySystem)], needs: null, more: Broken);
            _game.Write(Rival, typeof(ScenesOnDisk.QuietEntry), writes, needs: Bad);
        }
        else
        {
            _game.Write(Rival, typeof(ScenesOnDisk.QuietEntry), writes, needs: null, more: Broken);
        }

        using EngineSession session = _game.Start(_bridge, [Good, Rival]);

        KindsOf(session).Should().Equal(isBrokenInWhatItNeeds
            ? [(Bad, ModLeftOut.Refused), (Rival, ModLeftOut.NeedsAnother)]
            : [(Rival, ModLeftOut.Refused)]);
        session.Start.LeftOut[0].Reason.Should().Contain("No.Such.System");
        ScenesOnDisk.RunningIn(session).Should().Equal(Good);
    }

    /// <summary>
    /// The root mod could use the chosen one, and stays all the same. The mod that brought the chosen one along is not
    /// at fault.
    /// </summary>
    [Fact]
    public void AConflictWithARootMod_IsHeldAgainstTheOneThatCameIn()
    {
        const string Brings = "tests.chosen.brings";
        Type[] writes = [typeof(StartWithChosenModsTests.WritesTheHen)];
        _game.Write("tests.root.hen", typeof(ScenesOnDisk.QuietEntry), writes, needs: null, more: Optional(Bad));
        _game.Write(Bad, typeof(ScenesOnDisk.QuietEntry), writes);
        _game.Write(Brings, typeof(ScenesOnDisk.QuietEntry), [typeof(ScenesOnDisk.BusySystem)], needs: Bad);

        using EngineSession session = _game.Start(_bridge, [Brings, One], rootMods: "tests.root.hen");

        KindsOf(session).Should().Equal((Bad, ModLeftOut.Refused), (Brings, ModLeftOut.NeedsAnother));
        ScenesOnDisk.RunningIn(session).Should().BeEquivalentTo("tests.root.hen", One);
    }

    /// <summary>The refusal costs the session, and the memory of the mod stays with something behind its end.</summary>
    [Fact]
    public void MemoryThatAGivenUpSessionDidNotGetBack_IsInTheReport()
    {
        KeepsItself.Times = 1;
        _game.Write("tests.chosen.keeps", typeof(KeepsItself), typeof(ScenesOnDisk.BusySystem));
        _game.Write(Bad, typeof(ScenesOnDisk.QuietEntry), typeof(ScenesOnDisk.SystemThatCannotStart));

        using EngineSession session = _game.Start(_bridge, ["tests.chosen.keeps", Bad], hooks: CountTheClosed());

        _closed.Should().Be(1);
        AssertOnlyRefused(session, Bad);
        ValidationWarning warning = session.Start.Warnings.Should().ContainSingle().Subject;
        (warning.ModId, warning.Kind).Should().Be(("tests.chosen.keeps", ValidationWarningKind.MemoryNotReleased));
    }

    [Fact]
    public void WhatARefusedBatchLeftBehind_IsInTheReport()
    {
        _game.Write(Bad, typeof(ThrowsAtItsEnd), typeof(ScenesOnDisk.ReadsTheHenAndWritesTheEgg),
            typeof(ScenesOnDisk.ReadsTheEggAndWritesTheHen));

        using EngineSession session = _game.Start(_bridge, [Bad], hooks: CountTheClosed());

        _closed.Should().Be(0);
        ValidationWarning warning = session.Start.Warnings.Should().ContainSingle().Subject;
        (warning.ModId, warning.Kind).Should().Be((Bad, ValidationWarningKind.UnloadIncomplete));
        warning.Message.Should().Contain("not without a word");
    }

    /// <summary>A mod that is well is loaded by each try, and says the same at the end of each.</summary>
    [Fact]
    public void WhatTwoTriesLeftBehindAlike_IsInTheReportOnce()
    {
        const string Loud = "tests.chosen.a.loud";
        _game.Write(Loud, typeof(ThrowsAtItsEnd), typeof(ScenesOnDisk.BusySystem));
        foreach (string modId in new[] { Bad, Circle })
            _game.Write(modId, typeof(ScenesOnDisk.QuietEntry), typeof(ScenesOnDisk.SystemThatCannotStart));

        using EngineSession session = _game.Start(_bridge, [Loud, Bad, Circle], hooks: CountTheClosed());

        _closed.Should().Be(2);
        ScenesOnDisk.RunningIn(session).Should().Equal(Loud);
        ValidationWarning warning = session.Start.Warnings.Should().ContainSingle().Subject;
        (warning.ModId, warning.Kind).Should().Be((Loud, ValidationWarningKind.UnloadIncomplete));
    }

    /// <summary>
    /// A static field of a library holds the mod. That is no leak: the library goes with the session, and the mod with it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AModThatOnlyItsLibraryHolds_IsNotNamedForItsMemory(bool isRefused)
    {
        const string Kept = "tests.chosen.kept";
        TestManifest.Write(_game.PathOf(KeptByItsLibrary.Library), KeptByItsLibrary.Library, kind: "shared");
        new WrittenAssembly(KeptByItsLibrary.Library).WithStaticField(KeptByItsLibrary.Holder, KeptByItsLibrary.Field)
            .SaveTo(_game.PathOf(KeptByItsLibrary.Library));
        _game.Write(
            Kept, typeof(KeptByItsLibrary),
            [isRefused ? typeof(ScenesOnDisk.SystemThatCannotStart) : typeof(ScenesOnDisk.BusySystem)],
            needs: KeptByItsLibrary.Library);
        EngineSession session = _game.Start(_bridge, [Kept], hooks: CountTheClosed());
        _closed.Should().Be(isRefused ? 1 : 0);

        SessionEnd end = session.Close();

        session.Start.Warnings.Should().BeEmpty();
        end.Warnings.Should().BeEmpty();
        end.ModsThatKeptTheirMemory.Should().BeEmpty();
    }

    [Fact]
    public void WhatTheLoadOfAChosenModWarnsOf_IsInTheReportAndTheLog()
    {
        _game.Write(
            Bad, typeof(ScenesOnDisk.QuietEntry), [typeof(ScenesOnDisk.BusySystem)], needs: null,
            more: Optional("tests.absent"));
        var log = new StringWriter();

        using EngineSession session = _game.Start(
            _bridge, [Bad],
            hooks: new ShutdownTransactionHooks { Log = new EngineLog(() => TextWriter.Null, () => log) });

        ScenesOnDisk.RunningIn(session).Should().Equal(Bad);
        ValidationWarning warning = session.Start.Warnings.Should().ContainSingle().Subject;
        (warning.ModId, warning.Kind, warning.OtherModId).Should().Be(
            (Bad, ValidationWarningKind.OptionalDependencyAbsent, "tests.absent"));
        session.Dispose();
        log.ToString().Should().Contain($"[START][WARNING][{Bad}] ").And.Contain("tests.absent");
    }

    /// <summary>A disk that goes on changing could make the tries go on too, so the first look at it counts.</summary>
    [Fact]
    public void AModThatComesToTheDiskDuringTheStart_IsNotSeen()
    {
        const string Late = "tests.chosen.late";
        _game.Write(Bad, typeof(ScenesOnDisk.QuietEntry), typeof(ScenesOnDisk.SystemThatCannotStart));

        using EngineSession session = _game.Start(_bridge, [One, Bad, Late], hooks: new ShutdownTransactionHooks
        {
            OnStep = step =>
            {
                if (step == ShutdownStep.WorldDisposed && _closed++ == 0)
                    WriteAGood(Late);
            },
        });

        _closed.Should().Be(1);
        KindsOf(session).Should().Equal((Bad, ModLeftOut.Refused), (Late, ModLeftOut.NotOnDisk));
    }

    /// <summary>The caller has to learn why the scene does not start, and not what went wrong behind that.</summary>
    [Fact]
    public void ACloseThatThrowsBehindAFailedStart_DoesNotHideWhyItFailed()
    {
        _game.Write(Bad, typeof(ScenesOnDisk.QuietEntry), typeof(ScenesOnDisk.SystemThatCannotStart));
        var log = new StringWriter();

        Action start = () => _game.Start(_bridge, [One], hooks: new ShutdownTransactionHooks
        {
            Log = new EngineLog(() => TextWriter.Null, () => log),
            OnStep = step =>
            {
                if (step == ShutdownStep.WorldDisposed)
                    throw new InvalidOperationException("the end went wrong");
            },
        }, rootMods: Bad);

        start.Should().Throw<InvalidOperationException>().WithMessage("*the system cannot start*");
        log.ToString().Should().Contain("[SHUTDOWN][ERROR]").And.Contain("the end went wrong");
    }

    /// <summary>
    /// The exception goes on at once and can end the process, so the line must be out by then. A stream that takes its
    /// time shows it; with a fast one the line is out by chance.
    /// </summary>
    [Fact]
    public void WhatACloseBehindAFailedStartThrew_IsOutBeforeTheExceptionGoesOn()
    {
        _game.Write(Bad, typeof(ScenesOnDisk.QuietEntry), typeof(ScenesOnDisk.SystemThatCannotStart));
        var stream = new SlowStream();
        string outByThen = "";

        try
        {
            _game.Start(_bridge, hooks: new ShutdownTransactionHooks
            {
                Log = new EngineLog(() => TextWriter.Null, () => stream),
                OnStep = step =>
                {
                    if (step == ShutdownStep.WorldDisposed)
                        throw new InvalidOperationException("the end went wrong");
                },
            }, rootMods: Bad);
        }
        catch (InvalidOperationException)
        {
            outByThen = stream.Taken;
        }

        outByThen.Should().Contain("[SHUTDOWN][ERROR]").And.Contain("the end went wrong");
    }

    /// <summary>Takes a line only after a pause that is far shorter than the wait for a last word.</summary>
    private sealed class SlowStream : TextWriter
    {
        private volatile string _taken = "";

        public string Taken => _taken;

        public override Encoding Encoding => Encoding.UTF8;

        public override void WriteLine(string? value)
        {
            Thread.Sleep(20);
            _taken += value + "\n";
        }
    }

    private ShutdownTransactionHooks CountTheClosed() => new()
    {
        OnStep = step =>
        {
            // A start that does not end would run for ever here.
            if (step == ShutdownStep.WorldDisposed && ++_closed == 10)
                throw new TimeoutException("the start does not end");
        },
    };

    private static void AssertOnlyRefused(EngineSession session, params string[] modIds)
    {
        KindsOf(session).Should().Equal(modIds.Select(modId => (modId, ModLeftOut.Refused)));
        session.Health.Kind.Should().Be(EngineHealthKind.Normal);
    }

    private static IEnumerable<(string ModId, string Kind)> KindsOf(EngineSession session)
        => session.Start.LeftOut.Select(mod => (mod.ModId, mod.Kind));

    private static string Optional(string modId)
        => $"\"dependencies\": [{{ \"id\": \"{modId}\", \"optional\": true }}]";

    private void WriteAGood(string modId)
        => _game.Write(modId, typeof(ScenesOnDisk.QuietEntry), typeof(ScenesOnDisk.BusySystem));

    private void WriteACircle(string modId)
        => _game.Write(modId, typeof(ScenesOnDisk.QuietEntry), typeof(ScenesOnDisk.ReadsTheHenAndWritesTheEgg),
            typeof(ScenesOnDisk.ReadsTheEggAndWritesTheHen));

    private void WriteAListener(string modId, Type entry)
        => _game.Write(modId, entry, [], needs: WeatherOnDisk.Contracts,
            more: StartWithChosenModsTests.Capability("subscribe"));

    // It sends while it registers, and is refused before a system of it starts, so nothing of it was in the world.
    private void WriteASenderThatIsRefused(string modId, bool isNamedByItsError)
        => _game.Write(
            modId, isNamedByItsError ? typeof(SendsAndThrows) : typeof(SendsAndRegisters),
            [typeof(ScenesOnDisk.ReadsTheHenAndWritesTheEgg), typeof(ScenesOnDisk.ReadsTheEggAndWritesTheHen)],
            needs: WeatherOnDisk.Contracts, more: StartWithChosenModsTests.Capability("publish"));

    /// <summary>Something outside holds the first instances of it, and with them the memory of their mods.</summary>
    public abstract class KeepsItself : ScenesOnDisk.QuietEntry
    {
        internal static int Times { get; set; }

        public override void Initialize(IModApi api)
        {
            base.Initialize(api);
            if (Times-- > 0)
                Kept.Add(this);
        }
    }

    public abstract class ActsWhenItIsMade : ScenesOnDisk.QuietEntry
    {
        internal static Action? Act { get; set; }

        protected ActsWhenItIsMade() => Act?.Invoke();
    }

    public abstract class ThrowsAtItsEnd : ScenesOnDisk.QuietEntry
    {
        public override void Unload() => throw new InvalidOperationException("not without a word");
    }

    /// <summary>Puts itself into a static field of the library that it needs.</summary>
    public abstract class KeptByItsLibrary : ScenesOnDisk.QuietEntry
    {
        internal const string Library = "tests.lib.holds";
        internal const string Holder = Library + ".Holder";
        internal const string Field = "Kept";

        public override void Initialize(IModApi api)
        {
            base.Initialize(api);
            AssemblyLoadContext.GetLoadContext(GetType().Assembly)!.LoadFromAssemblyName(new AssemblyName(Library))
                .GetType(Holder, throwOnError: true)!.GetField(Field)!.SetValue(null, this);
        }
    }

    public abstract class SendsAndRegisters : ScenesOnDisk.QuietEntry
    {
        public override void Initialize(IModApi api)
        {
            base.Initialize(api);
            Type message = StartWithChosenModsTests.EventOf(this);
            typeof(IModApi).GetMethod(nameof(IModApi.Publish))!.MakeGenericMethod(message)
                .Invoke(api, [Activator.CreateInstance(message)]);
        }
    }

    public abstract class SendsAndThrows : SendsAndRegisters
    {
        public override void Initialize(IModApi api)
        {
            base.Initialize(api);
            throw new InvalidOperationException("that was all");
        }
    }

    public abstract class ListenerThatThrowsLater : ScenesOnDisk.QuietEntry
    {
        internal static int CallsThatAreFine { get; set; }

        public override void Initialize(IModApi api)
        {
            Type message = StartWithChosenModsTests.EventOf(this);
            Delegate handler = typeof(ListenerThatThrowsLater).GetMethod(nameof(Throw))!.MakeGenericMethod(message)
                .CreateDelegate(typeof(Action<>).MakeGenericType(message));
            typeof(IModApi).GetMethod(nameof(IModApi.Subscribe))!.MakeGenericMethod(message).Invoke(api, [handler]);
        }

        public static void Throw<T>(T message)
        {
            if (CallsThatAreFine-- <= 0)
                throw new InvalidOperationException("the weather is too much");
        }
    }
}
