using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Bus;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Scheduling;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// The transaction under random changes (MOD_OS_ARCHITECTURE section 8.3, the commit guarantee). Mods that need each
/// other, that publish while they start and while they leave, that want the same contract, component or core system,
/// and whose code breaks here and there are put in, exchanged and taken out, and a change can be given up at any step.
/// After each one the session holds what the active versions have registered and nothing else: the tables of the
/// pipeline and of the bus are compared as a whole, because what no case foresees shows only there.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class RandomExchangesTests
{
    private const int Mods = 5;
    private const int ChangesInAGame = 25;

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void AfterEachChange_TheSessionHoldsTheActiveVersions_AndNothingElse(int seed) => Play(seed, games: 5);

    [Theory]
    [Trait("Category", "Stress")]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(14)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(18)]
    public void AfterEachChange_TheSessionHoldsTheActiveVersions_AndNothingElse_InManyGames(int seed) => Play(seed, games: 40);

    private static void Play(int seed, int games)
    {
        var random = new Random(seed);
        var count = new Tally();
        for (int number = 0; number < games; number++)
        {
            using var game = new Game(random, count, $"seed {seed}, game {number}");
            for (int change = 0; change < ChangesInAGame; change++)
                game.ChangeTheMods();
            game.End();
        }

        // What never happens is not tested by it.
        count.Committed.Should().BeGreaterThan(games * 5);
        count.Refused.Should().BeGreaterThan(games * 2);
        count.Abandoned.Should().BeGreaterThan(games / 2);
        count.Exchanged.Should().BeGreaterThan(games * 5);
        count.AtFault.Should().BeGreaterThan(games);
        count.AnsweredWhileLeaving.Should().BePositive();
    }

    private sealed class Tally
    {
        public int Committed;
        public int Refused;
        public int Abandoned;
        public int Exchanged;
        public int AtFault;
        public int AnsweredWhileLeaving;
    }

    /// <summary>One session, and beside it what has to be in it.</summary>
    private sealed class Game(Random random, Tally count, string name) : IDisposable
    {
        private readonly ApplyHarness _engine = new(new Replaceable());
        private readonly Dictionary<string, ModVersion> _active = new();
        private readonly List<ModVersion> _all = new();
        private int _changes;

        private string At => $"{name}, change {_changes}";

        public void Dispose() => _engine.Dispose();

        public void ChangeTheMods()
        {
            _changes++;
            HashSet<string> atFault = _engine.Pipeline.GetModsAtFault().ToHashSet();
            HashSet<string> leaving = SomeThatCanLeave();
            HashSet<string> staying = _active.Keys.Where(id => !leaving.Contains(id) && !atFault.Contains(id)).ToHashSet();
            List<ModVersion> coming = SomeThatComeIn(staying);
            foreach (ModVersion version in _all)
                version.Given.Clear();
            var before = new Dictionary<string, ModVersion>(_active);

            ModIntegrationPipeline.ApplyRun run = _engine.Pipeline.BeginApply(
                InAnyOrder(coming.Select(version => version.Id)), InAnyOrder(leaving));
            bool isCommitted = Drive(run);

            foreach (string modId in run.UnloadedAtFault)
                _active.Remove(modId);
            count.AtFault += run.UnloadedAtFault.Count;
            if (isCommitted)
            {
                foreach (string modId in leaving)
                    _active.Remove(modId);
                foreach (ModVersion version in coming)
                    _active[version.Id] = version;
                count.Exchanged += coming.Count(version => before.ContainsKey(version.Id));
            }

            TheContractsWereThoseOfTheRightWorld(leaving.Select(id => before[id]).ToList(), coming);
            ForgetWhatWasNeverTaken();
            TheSessionHoldsTheActiveVersions();
            if (random.Next(2) == 0)
                TheActiveVersionsRun_AndNoOther();
        }

        public void End()
        {
            _engine.Pipeline.UnloadAll()
                .Should().NotContain(warning => warning.Kind == ValidationWarningKind.MemoryNotReleased, name);
            _active.Clear();
            TheSessionHoldsTheActiveVersions();
            foreach (ModVersion version in _all.Where(version => version.Initialized > 0))
            {
                (version.Initialized, version.Unloaded).Should().Be((1, 1), $"{name}, {version}");
                if (version.Started > 0)
                    (version.Started, version.Disposed).Should().Be((1, 1), $"{name}, {version}");
            }
            foreach (ModVersion version in _all)
                ModUnloadAssertions.AssertAlcReleasedWithin(version.Context!, context: $"{name}, {version}");
        }

        // A mod that needs one that leaves goes too: the menu asks for that as well.
        private HashSet<string> SomeThatCanLeave()
        {
            HashSet<string> leaving = _active.Keys.Where(_ => random.Next(3) == 0).ToHashSet();
            for (int i = 0; i < Mods; i++)
            {
                leaving.UnionWith(_active.Values
                    .Where(version => version.Manifest.Dependencies.Any(needed => leaving.Contains(needed.ModId)))
                    .Select(version => version.Id).ToList());
            }
            return leaving;
        }

        private List<ModVersion> SomeThatComeIn(HashSet<string> staying)
        {
            int[] arriving = Enumerable.Range(0, Mods)
                .Where(index => !staying.Contains(IdOf(index)) && random.Next(5) < 3).ToArray();
            bool isReplaced = staying.Any(id => _active[id].Manifest.Replaces.Count > 0);
            var coming = new List<ModVersion>();
            foreach (int index in arriving)
            {
                // Only on mods with a lower number, so that no circle comes about.
                ModDependency[] needs = Enumerable.Range(0, index)
                    .Where(other => (staying.Contains(IdOf(other)) || arriving.Contains(other)) && random.Next(3) == 0)
                    .Select(other => random.Next(2) == 0 ? ModDependency.Required(IdOf(other)) : ModDependency.Optional(IdOf(other)))
                    .ToArray();
                bool replaces = !isReplaced && random.Next(5) == 0;
                isReplaced |= replaces;

                var version = new ModVersion(_engine.Services, index, _all.Count, random, needs, replaces);
                PutIntoTheLoader(version);
                coming.Add(version);
                _all.Add(version);
            }
            return coming;
        }

        private List<string> InAnyOrder(IEnumerable<string> ids) => ids.OrderBy(_ => random.Next()).ToList();

        // In a frame of its own, so that the game holds the memory of no version.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void PutIntoTheLoader(ModVersion version)
        {
            bool isLoaded = _engine.Loader.TryGetLoaded(version.Id) is not null;
            if (isLoaded)
                _engine.AddVersion(version.Id, version.Initialize, manifest: version.Manifest, unload: version.Unload);
            else
                _engine.Add(version.Id, version.Initialize, manifest: version.Manifest, unload: version.Unload);
            LoadedMod mod = (isLoaded ? _engine.Loader.TryGetCandidate(version.Id) : _engine.Loader.TryGetLoaded(version.Id))!;
            version.Context = new WeakReference(mod.Context);
        }

        /// <summary>Drives the change to its end or gives it up on the way. Returns whether the new mods are active.</summary>
        private bool Drive(ModIntegrationPipeline.ApplyRun run)
        {
            int givenUpAfter = random.Next(4) == 0 ? random.Next(30) : int.MaxValue;
            for (int step = 0; step < givenUpAfter; step++)
            {
                if (run.Advance())
                {
                    Thread.Sleep(run.Next.Pause);
                    continue;
                }

                PipelineResult result = run.Result!;
                _ = result.Success ? count.Committed++ : count.Refused++;
                result.Warnings.Should().NotContain(warning => warning.Kind == ValidationWarningKind.MemoryNotReleased, At);
                result.Errors.Should().OnlyContain(
                    error => error.Message.Contains(ModVersion.Broken) || error.Message.Contains("already published by mod")
                        || error.Message.Contains("already registered by mod"),
                    At);
                return result.Success;
            }

            count.Abandoned++;
            bool isCommitted = run.Decided is { Success: true };
            run.Abandon();
            return isCommitted;
        }

        // A mod that stays is given the contract of a new one, because that is the one in force.
        private void TheContractsWereThoseOfTheRightWorld(List<ModVersion> left, List<ModVersion> coming)
        {
            foreach (ModVersion version in left)
            {
                count.AnsweredWhileLeaving += version.Given.Count;
                version.Given.Should().NotIntersectWith(coming, $"{At}: {version} ran beside them");
            }
            foreach (ModVersion version in coming)
                version.Given.Should().NotIntersectWith(left, $"{At}: {version} comes after them");
        }

        // A change that is given up before it has read the mods leaves them in the loader, as files stay on a disk.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void ForgetWhatWasNeverTaken()
        {
            for (int index = 0; index < Mods; index++)
            {
                string modId = IdOf(index);
                foreach (LoadedMod? mod in new[] { _engine.Loader.TryGetLoaded(modId), _engine.Loader.TryGetCandidate(modId) })
                {
                    if (mod is null || ReferenceEquals(_engine.Pipeline.GetActiveModForTests(modId), mod))
                        continue;
                    mod.Unit.Should().BeNull($"{At}: a mod that has started leaves with its change");
                    _engine.Loader.Unload(mod);
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void TheSessionHoldsTheActiveVersions()
        {
            _engine.ActiveIds().Should().BeEquivalentTo(_active.Keys, At);
            var loads = new HashSet<(string?, int)>();
            var units = new List<ModSubScheduler>();
            foreach (ModVersion version in _active.Values)
            {
                LoadedMod mod = _engine.Pipeline.GetActiveModForTests(version.Id)!;
                mod.Manifest.Should().BeSameAs(version.Manifest, At);
                _engine.Loader.TryGetLoaded(version.Id).Should().BeSameAs(mod, At);
                (mod.Unit!.IsHidden, mod.Unit.IsClosed).Should().Be((false, false), At);
                loads.Add((mod.ModId, mod.Load));
                units.Add(mod.Unit);
            }

            Field<List<ModSubScheduler>>(_engine.Registry, "_units").Should().BeEquivalentTo(
                units, options => options.ComparingByValue<ModSubScheduler>(), At);
            List<SystemBase> scheduled = _engine.Scheduler.Phases.SelectMany(phase => phase.Systems).ToList();
            scheduled.OfType<VersionSystem>().Select(system => system.Version).Should().BeEquivalentTo(
                _active.Values, options => options.ComparingByValue<ModVersion>(), At);
            scheduled.OfType<Replaceable>().Should().HaveCount(
                _active.Values.Any(version => version.Manifest.Replaces.Count > 0) ? 0 : 1, At);

            TheContractsAreOf(loads);
            TheBusIsOf(loads);
            TheFaultsAreOf(loads);
        }

        private void TheContractsAreOf(HashSet<(string?, int)> loads)
        {
            Field<HashSet<(string, int)>>(_engine.Contracts, "_hidden").Should().BeEmpty(At);
            foreach (IList entries in Field<IDictionary>(_engine.Contracts, "_entries").Values)
            {
                entries.Count.Should().Be(1, At);
                loads.Should().Contain((Property<string>(entries[0]!, "ModId"), Property<int>(entries[0]!, "Load")), At);
            }
        }

        private void TheBusIsOf(HashSet<(string?, int)> loads)
        {
            DomainEventBus bus = Field<DomainEventBus>(_engine.Services, "_bus");
            int handlers = 0;
            foreach (IList subscriptions in Field<IDictionary>(bus, "_handlers").Values)
            {
                foreach (object subscription in subscriptions)
                {
                    var owner = Property<SystemExecutionContext>(subscription, "CapturedContext");
                    loads.Should().Contain((owner.ModId, owner.ModLoad), At);
                    handlers++;
                }
            }
            handlers.Should().Be(_active.Count * ModVersion.Handlers, At);
            foreach (object queued in Field<IEnumerable>(bus, "_deferred"))
                loads.Should().Contain((Property<string>(queued, "ModId"), Property<int>(queued, "ModLoad")), At);
        }

        private void TheFaultsAreOf(HashSet<(string?, int)> loads)
        {
            ModQuarantine quarantine = Field<ModQuarantine>(_engine.Scheduler, "_quarantine");
            Field<IDictionary>(_engine.Faults, "_faults").Keys.Cast<(string?, int)>().Should().BeSubsetOf(loads, At);
            for (int index = 0; index < Mods; index++)
            {
                string modId = IdOf(index);
                quarantine.IsQuarantined(modId).Should().Be(_engine.Faults.HasFault(modId), $"{At}: {modId}");
                if (_active.ContainsKey(modId) && !_engine.Faults.HasFault(modId))
                    _engine.Faults.GetLastFault(modId).Should().BeNull($"{At}: {modId} is well");
            }
        }

        private void TheActiveVersionsRun_AndNoOther()
        {
            HashSet<string> atFault = _engine.Faults.GetFaultedMods().ToHashSet();
            foreach (ModVersion version in _all)
                (version.Ticks, version.Heard) = (0, 0);

            _engine.Tick();
            _engine.Services.Pawns.Publish(new Ping());

            foreach (ModVersion version in _all)
            {
                bool isActive = _active.ContainsValue(version);
                version.Ticks.Should().Be(isActive && !atFault.Contains(version.Id) ? 1 : 0, $"{At}, {version}");
                version.Heard.Should().Be(isActive ? 2 : 0, $"{At}, {version}: once by the mod and once by its system");
            }
        }
    }

    private static string IdOf(int index) => "tests.random.m" + index;

    private static T Field<T>(object owner, string name)
        => (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    private static T Property<T>(object owner, string name) => (T)owner.GetType().GetProperty(name)!.GetValue(owner)!;

    /// <summary>What the code of a version does besides.</summary>
    [Flags]
    private enum Habit
    {
        None = 0,
        PublishesInInitialize = 1,
        QueuesInInitialize = 2,
        PublishesInTheStartOfItsSystem = 4,
        QueuesInTheStartOfItsSystem = 8,
        PublishesInItsSeeder = 16,
        QueuesInEachTick = 32,
        PublishesInOnDispose = 64,
        QueuesInOnDispose = 128,
        SubscribesInOnDispose = 256,
        PublishesInUnload = 512,
        QueuesInUnload = 1024,
        SubscribesInUnload = 2048,
        ClaimsTheShelf = 4096,
        GivesTheFirst = 8192,
        GivesTheSecond = 16384,
        All = 32767,
    }

    /// <summary>Where the code of a version can throw.</summary>
    private enum Place
    {
        InitializeAtItsBegin,
        InitializeAtItsEnd,
        TheStartOfItsSystem,
        ItsSeeder,
        ATick,
        AHandlerOfTheMod,
        AHandlerOfItsSystem,
        OnDispose,
        Unload,
    }

    /// <summary>One version of a mod: its code, and what that did.</summary>
    private sealed class ModVersion
    {
        public const string Broken = "deliberately broken";

        /// <summary>One of the mod, and two of its system.</summary>
        public const int Handlers = 3;

        private readonly GameServices _services;
        private readonly int _serial;
        private readonly Habit _habits;
        private readonly HashSet<Place> _breaksAt;

        public ModVersion(
            GameServices services, int index, int serial, Random random, ModDependency[] needs, bool replaces)
        {
            _services = services;
            _serial = serial;
            Index = index;
            _habits = (Habit)random.Next((int)Habit.All + 1);

            // Otherwise hardly two mods would ever go together.
            if (index != 0 && random.Next(5) != 0)
                _habits &= ~Habit.GivesTheFirst;
            if (index != 1 && random.Next(5) != 0)
                _habits &= ~Habit.GivesTheSecond;
            if (index != 4 && random.Next(5) != 0)
                _habits &= ~Habit.ClaimsTheShelf;
            _breaksAt = Enum.GetValues<Place>().Where(_ => random.Next(40) == 0).ToHashSet();
            Manifest = new ModManifest
            {
                Id = Id, Name = Id, Version = $"1.0.{serial}", Dependencies = needs,
                Replaces = replaces ? [typeof(Replaceable).FullName!] : [],
            };
        }

        public int Index { get; }
        public string Id => IdOf(Index);
        public ModManifest Manifest { get; }
        public WeakReference? Context { get; set; }

        /// <summary>The versions whose contracts it was given during the last change.</summary>
        public HashSet<ModVersion> Given { get; } = new();

        public int Initialized { get; private set; }
        public int Started { get; private set; }
        public int Disposed { get; private set; }
        public int Unloaded { get; private set; }
        public int Ticks { get; set; }
        public int Heard { get; set; }

        public override string ToString() => $"{Id} #{_serial} ({_habits}; breaks at: {string.Join(", ", _breaksAt)})";

        public void Initialize(IModApi api)
        {
            Initialized++;
            api.Subscribe<Ping>(_ =>
            {
                Heard++;
                Ask(api);
                BreakAt(Place.AHandlerOfTheMod);
            });
            Ask(api);
            BreakAt(Place.InitializeAtItsBegin);
            if (Does(Habit.ClaimsTheShelf))
                api.RegisterManagedComponent<Shelf>();
            if (Does(Habit.GivesTheFirst))
                api.PublishContract<IFirst>(new GivenBy(this));
            if (Does(Habit.GivesTheSecond))
                api.PublishContract<ISecond>(new GivenBy(this));
            RegisterSystem(api);
            api.RegisterWorldSeeder(context =>
            {
                if (Does(Habit.PublishesInItsSeeder))
                    context.Publish(new Ping());
                BreakAt(Place.ItsSeeder);
            });
            if (Does(Habit.PublishesInInitialize))
                api.Publish(new Ping());
            if (Does(Habit.QueuesInInitialize))
                api.Publish(new Later());
            BreakAt(Place.InitializeAtItsEnd);
        }

        // One graph holds one system of a type.
        private void RegisterSystem(IModApi api)
        {
            switch (Index)
            {
                case 0: api.RegisterSystem(_ => new SystemOf0(this)); break;
                case 1: api.RegisterSystem(_ => new SystemOf1(this)); break;
                case 2: api.RegisterSystem(_ => new SystemOf2(this)); break;
                case 3: api.RegisterSystem(_ => new SystemOf3(this)); break;
                default: api.RegisterSystem(_ => new SystemOf4(this)); break;
            }
        }

        private void Ask(IModApi api)
        {
            if (api.TryGetContract(out IFirst? first))
                Given.Add(first!.Of);
            if (api.TryGetContract(out ISecond? second))
                Given.Add(second!.Of);
        }

        public void Start(IGameServices services)
        {
            Started++;
            services.Pawns.Subscribe<Ping>(_ =>
            {
                Heard++;
                BreakAt(Place.AHandlerOfItsSystem);
            });
            services.Pawns.Subscribe<Later>(_ => { });
            Say(services, Habit.PublishesInTheStartOfItsSystem, Habit.QueuesInTheStartOfItsSystem);
            BreakAt(Place.TheStartOfItsSystem);
        }

        public void Tick(IGameServices services)
        {
            Ticks++;
            Say(services, Habit.None, Habit.QueuesInEachTick);
            BreakAt(Place.ATick);
        }

        public void Dispose(IGameServices services)
        {
            Disposed++;
            if (Does(Habit.SubscribesInOnDispose))
                services.Pawns.Subscribe<Ping>(_ => Heard++);
            Say(services, Habit.PublishesInOnDispose, Habit.QueuesInOnDispose);
            BreakAt(Place.OnDispose);
        }

        public void Unload()
        {
            Unloaded++;

            // The loader takes out a version that no change has taken, and that one has no context to speak from.
            if (Initialized == 0)
                return;
            if (Does(Habit.SubscribesInUnload))
                _services.Pawns.Subscribe<Ping>(_ => Heard++);
            Say(_services, Habit.PublishesInUnload, Habit.QueuesInUnload);
            BreakAt(Place.Unload);
        }

        private void Say(IGameServices services, Habit publishes, Habit queues)
        {
            if (Does(publishes))
                services.Pawns.Publish(new Ping());
            if (Does(queues))
                services.Pawns.Publish(new Later());
        }

        private bool Does(Habit habit) => (_habits & habit) != Habit.None;

        private void BreakAt(Place place)
        {
            if (_breaksAt.Contains(place))
                throw new InvalidOperationException($"{Broken} at {place}");
        }
    }

    public sealed record Ping : IEvent;

    [Deferred]
    public sealed record Later : IEvent;

    private interface IFirst : IModContract
    {
        ModVersion Of { get; }
    }

    private interface ISecond : IModContract
    {
        ModVersion Of { get; }
    }

    private sealed class GivenBy(ModVersion of) : IFirst, ISecond
    {
        public ModVersion Of => of;
    }

    [ManagedStorage]
    public sealed class Shelf : IComponent { }

    [BridgeImplementation(Replaceable = true)]
    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.REALTIME)]
    public sealed class Replaceable : SystemBase
    {
        public override void Update(float delta) { }
    }

    private abstract class VersionSystem(ModVersion version) : SystemBase
    {
        public ModVersion Version => version;

        protected override void OnInitialize() => version.Start(Services);

        public override void Update(float delta) => version.Tick(Services);

        protected override void OnDispose() => version.Dispose(Services);
    }

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.REALTIME)]
    private sealed class SystemOf0(ModVersion version) : VersionSystem(version);

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.REALTIME)]
    private sealed class SystemOf1(ModVersion version) : VersionSystem(version);

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.REALTIME)]
    private sealed class SystemOf2(ModVersion version) : VersionSystem(version);

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.REALTIME)]
    private sealed class SystemOf3(ModVersion version) : VersionSystem(version);

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.REALTIME)]
    private sealed class SystemOf4(ModVersion version) : VersionSystem(version);
}
