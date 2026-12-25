using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using AwesomeAssertions;
using DualFrontier.Application.Bridge;
using DualFrontier.Application.Bridge.Commands;
using DualFrontier.Application.Loop;
using DualFrontier.Application.Modding;
using DualFrontier.Application.Settings;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Modding;
using DualFrontier.Contracts.Sdk;
using DualFrontier.Core.Diagnostics;
using DualFrontier.Core.Interop;
using DualFrontier.Modding.Tests.Menu;
using DualFrontier.Modding.Tests.Pipeline;
using Xunit;

namespace DualFrontier.Modding.Tests.Loop;

/// <summary>
/// A scene that starts with the mods the player has chosen. A mod that cannot come in is named and left out, and costs
/// no other one its place; only the root mods are fatal.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class StartWithChosenModsTests : IDisposable
{
    private const string One = ScenesOnDisk.GoodOne;
    private const string Two = ScenesOnDisk.GoodTwo;
    private const string Bad = "tests.chosen.bad";
    private const string WeatherEvent = "DualFrontier.Mod.Weather.Contracts.WeatherChangedEvent";

    private readonly ScenesOnDisk _game = new();
    private readonly PresentationBridge _bridge = new();

    public StartWithChosenModsTests()
    {
        _game.Write(One, typeof(ScenesOnDisk.QuietEntry), typeof(ScenesOnDisk.BusySystem));
        _game.Write(Two, typeof(ScenesOnDisk.QuietEntry), typeof(ScenesOnDisk.BusySystem));
    }

    public void Dispose() => _game.Dispose();

    /// <summary>The settings hold what the player switched on, and he never sees the library as a mod to switch.</summary>
    [Fact]
    public void WeatherAlone_BringsItsLibrary()
    {
        _game.CopyTheWeather();

        using EngineSession session = _game.Start(_bridge, [WeatherOnDisk.Weather]);

        ScenesOnDisk.RunningIn(session).Should().BeEquivalentTo(WeatherOnDisk.Weather, WeatherOnDisk.Contracts);
        session.Start.CameAlong.Should().Equal(WeatherOnDisk.Contracts);
        session.Start.LeftOut.Should().BeEmpty();
    }

    [Fact]
    public void AnIdThatIsNotOnTheDisk_IsNamedAndLeftOut()
    {
        using EngineSession session = _game.Start(_bridge, [One, "tests.chosen.gone"]);

        ScenesOnDisk.RunningIn(session).Should().Equal(One);
        ModLeftOut gone = session.Start.LeftOut.Should().ContainSingle().Subject;
        (gone.ModId, gone.Kind, gone.Version).Should().Be(("tests.chosen.gone", ModLeftOut.NotOnDisk, ""));
    }

    [Fact]
    public void AModThatIsOffAfterAnError_StaysOut()
    {
        using EngineSession session = _game.Start(
            _bridge, [One, Two],
            modId => modId == Two ? new ModOffRecord("fault", "it broke last time", "1.0.0", Tick: 7, At: "") : null);

        ScenesOnDisk.RunningIn(session).Should().Equal(One);
        session.Start.LeftOut.Should().Equal(new ModLeftOut(Two, ModLeftOut.Off, "it broke last time", "1.0.0"));
    }

    public static TheoryData<string, string> Stages => new()
    {
        { "tests.bad.manifest", "99" },
        { "tests.bad.nofile", "tests.bad.nofile.dll" },
        { "tests.bad.noise", "tests.bad.noise" },
        { "tests.bad.constructor", "it cannot be made" },
        { "tests.bad.check", "No.Such.System" },
        { "tests.bad.entry", "threw during Initialize" },
        { ScenesOnDisk.NeededBad, "the system cannot start" },
        { ScenesOnDisk.Seeder, "the seed is bad" },
        { ScenesOnDisk.Nameless, "graph" },
    };

    [Theory]
    [MemberData(nameof(Stages))]
    public void ARefusedMod_IsNamedAndLeftOut_AndTheOthersRun(string modId, string says)
    {
        using var game = new ScenesOnDisk();
        game.WriteOneModOfEachKind();
        var log = new StringWriter();

        using EngineSession session = game.Start(
            _bridge, [One, modId, Two, WeatherOnDisk.Weather],
            hooks: new ShutdownTransactionHooks { Log = new EngineLog(() => TextWriter.Null, () => log) });

        ScenesOnDisk.RunningIn(session).Should().BeEquivalentTo(One, Two, WeatherOnDisk.Weather, WeatherOnDisk.Contracts);
        ModLeftOut refused = session.Start.LeftOut.Should().ContainSingle().Subject;
        (refused.ModId, refused.Kind, refused.Version).Should().Be((modId, ModLeftOut.Refused, "1.0.0"));
        refused.Reason.Should().Contain(says);
        session.Health.Kind.Should().Be(EngineHealthKind.Normal);
        session.Dispose();
        log.ToString().Should().Contain($"[START][WARNING][{modId}] ").And.Contain(says);
    }

    [Fact]
    public void ASystemThatThrowsInInitialize_IsNamedByItsMod()
    {
        _game.Write(Bad, typeof(ScenesOnDisk.QuietEntry), typeof(ScenesOnDisk.SystemThatCannotStart));

        using EngineSession session = _game.Start(_bridge, [One, Bad]);

        session.Start.LeftOut.Should().ContainSingle().Which.ModId.Should().Be(Bad);
        ScenesOnDisk.RunningIn(session).Should().Equal(One);
    }

    /// <summary>The mod gets no lasting entry: it comes back by itself once the other one is all right again.</summary>
    [Theory]
    [InlineData(ScenesOnDisk.NeededBad, ScenesOnDisk.NeedsBad)]
    [InlineData(ScenesOnDisk.BadLibrary, ScenesOnDisk.NeedsBadLibrary)]
    public void AModThatNeedsARefusedOne_IsLeftOut_ButNotRefused(string refused, string needsIt)
    {
        using var game = new ScenesOnDisk();
        game.WriteOneModOfEachKind();

        using EngineSession session = game.Start(_bridge, [needsIt, One]);

        session.Start.LeftOut.Select(mod => (mod.ModId, mod.Kind)).Should().BeEquivalentTo(
            [(refused, ModLeftOut.Refused), (needsIt, ModLeftOut.NeedsAnother)]);
        ScenesOnDisk.RunningIn(session).Should().Equal(One);
        session.Start.CameAlong.Should().BeEmpty();
    }

    /// <summary>
    /// A mod whose needed one has no file fails to load as well, and that is no reason against it.
    /// </summary>
    [Fact]
    public void AnErrorThatFollowsFromAnother_IsNotHeldAgainstTheMod()
    {
        TestManifest.Write(_game.PathOf(Bad), Bad, kind: "shared");
        const string Needs = "tests.chosen.needs";
        TestManifest.Write(
            _game.PathOf(Needs), Needs, more: $"\"dependencies\": [{{ \"id\": \"{Bad}\" }}]");

        using EngineSession session = _game.Start(_bridge, [One, Needs]);

        session.Start.LeftOut.Select(mod => (mod.ModId, mod.Kind)).Should().BeEquivalentTo(
            [(Bad, ModLeftOut.Refused), (Needs, ModLeftOut.NeedsAnother)]);
    }

    [Fact]
    public void AnErrorThatNamesNoMod_CostsOnlyItsGroup()
    {
        _game.Write(Bad, typeof(ScenesOnDisk.QuietEntry), typeof(ScenesOnDisk.ReadsTheHenAndWritesTheEgg),
            typeof(ScenesOnDisk.ReadsTheEggAndWritesTheHen));
        _game.CopyTheWeather();
        _game.Write(
            ScenesOnDisk.NeedsGood, typeof(ScenesOnDisk.QuietEntry), [typeof(ScenesOnDisk.BusySystem)], needs: One);

        // The first of them runs already when it is asked for again by the group of the second.
        using EngineSession session = _game.Start(_bridge, [One, ScenesOnDisk.NeedsGood, Bad, WeatherOnDisk.Weather]);

        ScenesOnDisk.RunningIn(session).Should().BeEquivalentTo(
            One, ScenesOnDisk.NeedsGood, WeatherOnDisk.Weather, WeatherOnDisk.Contracts);
        session.Start.LeftOut.Should().ContainSingle().Which.ModId.Should().Be(Bad);
    }

    /// <summary>Which of the two is wanted only the player can say, so neither comes in before the other.</summary>
    [Fact]
    public void TwoModsThatWriteTheSame_AreBothRefused()
    {
        _game.Write(Bad, typeof(ScenesOnDisk.QuietEntry), typeof(WritesTheHen));
        _game.Write("tests.chosen.rival", typeof(ScenesOnDisk.QuietEntry), typeof(WritesTheHen));

        using EngineSession session = _game.Start(_bridge, [One, Bad, "tests.chosen.rival"]);

        session.Start.LeftOut.Select(mod => (mod.ModId, mod.Kind)).Should().Equal(
            (Bad, ModLeftOut.Refused), ("tests.chosen.rival", ModLeftOut.Refused));
        ScenesOnDisk.RunningIn(session).Should().Equal(One);
    }

    /// <summary>
    /// The mod has made an entity and shown it when its second system throws. Neither may be in the scene that starts
    /// in the end, and nobody sees what the first try had drawn.
    /// </summary>
    [Fact]
    public void ARefusalBehindTheStartOfItsSystems_GivesANewSession_WithAnEmptyQueue()
    {
        _game.Write(Bad, typeof(ScenesOnDisk.QuietEntry), typeof(ScenesOnDisk.BusySystem),
            typeof(ScenesOnDisk.SystemThatCannotStart));
        var steps = new List<ShutdownStep>();

        using EngineSession session = _game.Start(
            _bridge, [One, Bad], hooks: new ShutdownTransactionHooks { OnStep = steps.Add });

        steps.Should().ContainSingle(step => step == ShutdownStep.WorldDisposed, "the first session is closed");
        EntitiesIn(session).Should().Be(1, "the one of the good mod");
        var told = new List<IRenderCommand>();
        _bridge.DrainCommands(told.Add);
        told.Should().ContainSingle().Which.Should().BeOfType<EntityAppearedCommand>();
    }

    /// <summary>What is refused before its systems start has had no world, and the root mods are not loaded twice for it.</summary>
    [Fact]
    public void ARefusalBeforeTheStartOfItsSystems_KeepsTheSession()
    {
        TestManifest.Write(_game.PathOf(Bad), Bad);
        var steps = new List<ShutdownStep>();

        using EngineSession session = _game.Start(
            _bridge, [One, Bad], hooks: new ShutdownTransactionHooks { OnStep = steps.Add });

        session.Start.LeftOut.Should().ContainSingle();
        steps.Should().BeEmpty();
    }

    [Theory]
    [InlineData(ScenesOnDisk.NeededBad)]
    [InlineData("tests.bad.entry")]
    [InlineData("tests.bad.nofile")]
    public void ARootModThatFails_IsStillFatal(string root)
    {
        using var game = new ScenesOnDisk();
        game.WriteOneModOfEachKind();

        Action start = () => game.Start(_bridge, [One], rootMods: root);

        start.Should().Throw<Exception>().Which.Should().Match<Exception>(
            ex => ex is CannotStartException || ex is InvalidOperationException).And.Match<Exception>(
            ex => ex.Message.Contains(root));
    }

    /// <summary>
    /// A chosen mod that breaks while the others still come in would be unloaded by their batch, and nobody would hear
    /// of it.
    /// </summary>
    [Fact]
    public void AChosenModThatBreaksDuringTheStart_IsRefused()
    {
        WriteAListener(Bad);
        WriteASender("tests.chosen.sender");
        WriteACircle("tests.chosen.circle");
        _game.CopyTheWeather();

        // The circle makes them come one by one, by their ids. So the listener and the sender run when the last is to
        // come in.
        using EngineSession session = _game.Start(_bridge, [Bad, "tests.chosen.circle", "tests.chosen.sender", One]);

        session.Start.LeftOut.Select(mod => (mod.ModId, mod.Kind)).Should().Equal(
            (Bad, ModLeftOut.Refused), ("tests.chosen.circle", ModLeftOut.Refused));
        session.Start.LeftOut[0].Reason.Should().Contain("the weather is too much");
        ScenesOnDisk.RunningIn(session).Should().BeEquivalentTo("tests.chosen.sender", One, WeatherOnDisk.Contracts);
        session.Health.Kind.Should().Be(EngineHealthKind.Normal);
    }

    /// <summary>A part of the scene that is at fault stays in it, as it does without a chosen mod.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARootModThatIsAtFault_IsNotUnloadedByTheChosenMods(bool byAChosenMod)
    {
        const string Listener = "tests.root.listener";
        const string Sender = "tests.chosen.a.sender";
        WriteAListener(Listener);
        WriteASender(Sender);
        WriteACircle("tests.chosen.circle");
        _game.CopyTheWeather();
        string[] roots = byAChosenMod
            ? [WeatherOnDisk.Contracts, Listener] : [WeatherOnDisk.Contracts, Listener, Sender];
        string[] chosen = byAChosenMod ? [Sender, "tests.chosen.circle", One] : [One];

        using EngineSession session = _game.Start(_bridge, chosen, rootMods: roots);

        ScenesOnDisk.RunningIn(session).Should().Contain(Listener);
        if (byAChosenMod)
        {
            session.Start.LeftOut.Select(mod => (mod.ModId, mod.Kind)).Should().Equal(
                (Sender, ModLeftOut.Refused), ("tests.chosen.circle", ModLeftOut.Refused));
            ScenesOnDisk.RunningIn(session).Should().Contain(One);
            session.Health.Kind.Should().Be(EngineHealthKind.Normal);
        }
        else
        {
            ModLeftOut left = session.Start.LeftOut.Should().ContainSingle().Subject;
            (left.ModId, left.Kind).Should().Be((One, ModLeftOut.NeedsAnother));
            left.Reason.Should().Contain(Listener);
            session.Health.Kind.Should().Be(EngineHealthKind.Degraded);
        }
    }

    [Fact]
    public void AStartWithoutAChoice_SaysNothingOfOne()
    {
        using EngineSession session = _game.Start(_bridge);

        ScenesOnDisk.RunningIn(session).Should().BeEmpty();
        session.Start.LeftOut.Should().BeEmpty();
        session.Start.CameAlong.Should().BeEmpty();
    }

    private static int EntitiesIn(EngineSession session)
        => ((NativeWorld)typeof(EngineSession).GetField("_world", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(session)!).EntityCount;

    private void WriteACircle(string modId)
        => _game.Write(modId, typeof(ScenesOnDisk.QuietEntry), typeof(ScenesOnDisk.ReadsTheHenAndWritesTheEgg),
            typeof(ScenesOnDisk.ReadsTheEggAndWritesTheHen));

    private void WriteAListener(string modId)
        => _game.Write(modId, typeof(ListenerThatThrows), [], needs: WeatherOnDisk.Contracts, more: Capability("subscribe"));

    private void WriteASender(string modId)
        => _game.Write(modId, typeof(SenderAtItsStart), [], needs: WeatherOnDisk.Contracts, more: Capability("publish"));

    internal static string Capability(string verb)
        => $"\"capabilities\": {{ \"required\": [\"mod.{WeatherOnDisk.Contracts}.{verb}:{WeatherEvent}\"] }}";

    /// <summary>Its handler throws, and the bus holds that against the mod.</summary>
    public abstract class ListenerThatThrows : ScenesOnDisk.QuietEntry
    {
        public override void Initialize(IModApi api)
        {
            Type message = EventOf(this);
            Delegate handler = typeof(ListenerThatThrows).GetMethod(nameof(Throw))!.MakeGenericMethod(message)
                .CreateDelegate(typeof(Action<>).MakeGenericType(message));
            typeof(IModApi).GetMethod(nameof(IModApi.Subscribe))!.MakeGenericMethod(message).Invoke(api, [handler]);
        }

        public static void Throw<T>(T message) => throw new InvalidOperationException("the weather is too much");
    }

    /// <summary>Sends as the last thing of the start.</summary>
    public abstract class SenderAtItsStart : ScenesOnDisk.QuietEntry
    {
        public override void Initialize(IModApi api)
        {
            Type message = EventOf(this);
            api.RegisterWorldSeeder(context => typeof(ISystemContext).GetMethod(nameof(ISystemContext.Publish))!
                .MakeGenericMethod(message).Invoke(context, [Activator.CreateInstance(message)]));
        }
    }

    [SystemAccess(reads: new Type[0], writes: new[] { typeof(ScenesOnDisk.Hen) })]
    public abstract class WritesTheHen : ISimulationSystem
    {
        public void Initialize(ISystemContext context) { }

        public void Tick(ISystemContext context) { }

        public void OnDispose() { }
    }

    internal static Type EventOf(IMod mod)
        => AssemblyLoadContext.GetLoadContext(mod.GetType().Assembly)!
            .LoadFromAssemblyName(new AssemblyName(WeatherOnDisk.Contracts)).GetType(WeatherEvent, throwOnError: true)!;
}
