using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text;
using AwesomeAssertions;
using DualFrontier.Application.Bridge;
using DualFrontier.Application.Distribution;
using DualFrontier.Application.Loop;
using DualFrontier.Application.Modding;
using DualFrontier.Application.Settings;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Distribution;
using DualFrontier.Contracts.Modding;
using DualFrontier.Contracts.Sdk;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Interop.Marshalling;
using DualFrontier.Modding.Tests.Menu;
using DualFrontier.Modding.Tests.Pipeline;
using Xunit;

namespace DualFrontier.Modding.Tests.Loop;

/// <summary>
/// One process runs scene after scene. Each is the first one over again, whatever ran before it and however it was
/// refused, and none leaves anything behind.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class ScenesInARowTests
{
    private const int Ticks = 200;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TwentyScenes_OverOneProcess_AreTheSame_AndLeaveNoLoadContext(bool withWeather)
    {
        DistributionManifest shipped = DistributionManifestLoader.Load(Path.Combine(Repository.Root, "game.manifest.json"));
        using var game = new ScenesOnDisk(shipped);
        game.CopyTheShippedMods();
        string[] chosen = withWeather ? [WeatherOnDisk.Weather] : [];

        PlayedScene first = game.Play(Ticks, chosen);
        first.State.Should().Contain("Position", "the scene has something in it that can differ");
        for (int number = 2; number <= 20; number++)
            game.Play(Ticks, chosen).Should().Be(first, $"scene {number} is the first one over again");

        game.NothingIsLeft("after twenty scenes");
    }

    /// <summary>
    /// Nothing in the engine sets a slot in flight between two scenes, so the test does. The next scene would miss its
    /// fence for it, and a missed fence ends the process.
    /// </summary>
    [Fact]
    public void ASceneThatLeftASlotInFlight_DoesNotSpoilTheNext()
    {
        using var game = new ScenesOnDisk();
        try
        {
            PipelineSlotInterop.Reset();
            PipelineSlotInterop.Init().Should().BeTrue();
            // It gives a pointer, and this project has no unsafe code.
            typeof(PipelineSlotInterop).GetMethod(nameof(PipelineSlotInterop.AllocateSlot))!.Invoke(null, [1UL]);
            PipelineSlotInterop.IsQuiescent().Should().BeFalse("the slot is in flight");
            ShutdownAbortReport? abort = null;

            game.Start(new PresentationBridge(), hooks: new ShutdownTransactionHooks
            {
                FenceDeadline = TimeSpan.FromMilliseconds(50),
                OnAbort = report => abort = report,
            }).Close();

            abort.Should().BeNull();
        }
        finally
        {
            PipelineSlotInterop.Reset();
        }
    }

    /// <summary>
    /// The list has no owner in the engine yet. A scene would find in it what an earlier one had asked for.
    /// </summary>
    [Fact]
    public void ASceneThatLeftAComputeDispatch_DoesNotGiveItToTheNext()
    {
        // The list only compares the address.
        const nint Slot = 64;
        using var game = new ScenesOnDisk();
        try
        {
            df_scheduler_register_compute_dispatch(Slot, 0, 0, 1, 1, 1).Should().Be(1);
            df_scheduler_compute_dispatch_count(Slot).Should().Be(1);

            using EngineSession next = game.Start(new PresentationBridge());

            df_scheduler_compute_dispatch_count(Slot).Should().Be(0);
        }
        finally
        {
            PhaseComputeInterop.Reset();
        }
    }

    [Fact]
    public void TheUnloadsOfASession_FindTheSimulationPaused()
    {
        using var game = new ScenesOnDisk();
        game.CopyFixture("Fixture.FaultyMod");
        bool before = ModUnloadInterop.IsSimPaused();
        try
        {
            EngineSession session = game.Start(new PresentationBridge(), ["tests.faulty"]);
            ModUnloadInterop.SetSimPaused(false);

            SessionEnd end = session.Close();

            end.UnloadedMods.Should().Be(1);
            end.Warnings.Should().BeEmpty();
        }
        finally
        {
            ModUnloadInterop.SetSimPaused(before);
        }
    }

    /// <summary>
    /// The player chooses anything: mods that run, mods that break at every stage of a start, some that need those, one
    /// that is off and one that is gone. What a scene leaves out, and why, follows from the choice alone. What runs in it
    /// follows from the mods that it has alone, and not from those that were tried on the way.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void WhateverIsChosen_TheSceneIsThatOfTheModsItHas_AndNothingIsLeft(int seed) => PlayAtRandom(seed, scenes: 80);

    [Theory]
    [Trait("Category", "Stress")]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(14)]
    public void WhateverIsChosen_TheSceneIsThatOfTheModsItHas_AndNothingIsLeft_InManyScenes(int seed)
        => PlayAtRandom(seed, scenes: 300);

    private static void PlayAtRandom(int seed, int scenes)
    {
        var random = new Random(seed);
        using var game = new ScenesOnDisk();
        IReadOnlyDictionary<string, string> wrong = game.WriteOneModOfEachKind();
        string[] all = [.. ScenesOnDisk.Good, .. wrong.Keys, WeatherOnDisk.Weather];
        var stateOf = new Dictionary<string, string>();
        var hasRefused = new HashSet<string>();

        for (int number = 0; number < scenes; number++)
        {
            // Few of them, or nearly every scene would hold every kind of fault.
            int count = random.Next(6);
            string[] chosen = all.OrderBy(_ => random.Next()).Take(count).ToArray();
            string at = $"seed {seed}, scene {number}, chosen: {string.Join(", ", chosen)}";

            PlayedScene scene = game.Play(ticks: 12, chosen, ScenesOnDisk.OffRecordOf);

            var shouldRun = new SortedSet<string>(StringComparer.Ordinal);
            var isOut = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (string modId in chosen)
            {
                if (wrong.TryGetValue(modId, out string? kind))
                    isOut.Add(modId, kind);
                else
                    shouldRun.UnionWith(ScenesOnDisk.WithWhatItNeeds(modId));
            }
            if (chosen.Contains(ScenesOnDisk.NeedsBadLibrary))
                isOut.Add(ScenesOnDisk.BadLibrary, ModLeftOut.Refused);
            if (chosen.Contains(ScenesOnDisk.NeedsBad))
                isOut[ScenesOnDisk.NeededBad] = ModLeftOut.Refused;
            scene.Mods.Should().Be(string.Join(", ", shouldRun), at);
            scene.LeftOut.Should().Be(string.Join(", ", isOut.Select(mod => $"{mod.Key} {mod.Value}")), at);
            scene.CameAlong.Should().Be(string.Join(", ", shouldRun.Except(chosen)), at);
            hasRefused.UnionWith(isOut.Keys);

            if (!stateOf.TryAdd(scene.Mods, scene.State))
                scene.State.Should().Be(stateOf[scene.Mods], $"{at}; an earlier scene had the same mods");
            game.NothingIsLeft(at);
        }

        // What never happens is not tested by it.
        hasRefused.Should().Contain(wrong.Keys);
        stateOf.Count.Should().BeGreaterThan(3);
    }

    [DllImport("DualFrontier.Core.Native", CallingConvention = CallingConvention.Cdecl)]
    private static extern int df_scheduler_register_compute_dispatch(
        nint slot, nint pipeline, nint descriptorSet, int x, int y, int z);

    [DllImport("DualFrontier.Core.Native", CallingConvention = CallingConvention.Cdecl)]
    private static extern int df_scheduler_compute_dispatch_count(nint slot);
}

/// <summary>What one scene was, in words, so that two of them can be compared.</summary>
/// <param name="Mods">The mods beside the root mods, by id.</param>
/// <param name="LeftOut">What it started without, with the kind of the reason.</param>
/// <param name="CameAlong">What came in only because of another one.</param>
/// <param name="State">
/// Every component of every entity after the last tick, and everything the presentation tier was told.
/// </param>
internal sealed record PlayedScene(string Mods, string LeftOut, string CameAlong, string State);

/// <summary>
/// The folder of a game, over which scenes are started one after another, and the mods for it that go wrong in one way
/// each. Their code is in this assembly; the file of such a mod holds only empty classes that derive from it, and for
/// that this class is public.
/// </summary>
public sealed class ScenesOnDisk : IDisposable
{
    internal const string GoodOne = "tests.good.one";
    internal const string GoodTwo = "tests.good.two";
    internal const string NeedsGood = "tests.good.needs";
    internal const string NeedsBad = "tests.bad.needs";
    internal const string NeededBad = "tests.bad.system";
    internal const string BadLibrary = "tests.bad.shared";
    internal const string NeedsBadLibrary = "tests.bad.needslibrary";
    internal const string Nameless = "tests.bad.graph";
    internal const string Seeder = "tests.bad.seeder";
    internal const string Off = "tests.bad.off";
    internal const string Gone = "tests.bad.gone";

    internal static readonly string[] Good = [GoodOne, GoodTwo, NeedsGood];

    private readonly TemporaryMods _mods = new(EngineComposer.ModsDirectoryName);
    private readonly DistributionManifest _manifest;

    // A context that has begun to unload is in no list of the runtime, also when it never goes. So each one is noted
    // when an assembly comes into it, those of a try that is given up too.
    private readonly List<WeakReference> _contexts = new();

    internal ScenesOnDisk(DistributionManifest? manifest = null)
    {
        _manifest = manifest ?? EmptyDistribution.Manifest;
        AppDomain.CurrentDomain.AssemblyLoad += NoteTheContext;
    }

    internal string Root => Path.GetDirectoryName(_mods.Root)!;

    public void Dispose()
    {
        AppDomain.CurrentDomain.AssemblyLoad -= NoteTheContext;
        _mods.Dispose();
    }

    private void NoteTheContext(object? sender, AssemblyLoadEventArgs loaded)
    {
        if (AssemblyLoadContext.GetLoadContext(loaded.LoadedAssembly) is { } context
            and (ModLoadContext or SharedModLoadContext))
        {
            _contexts.Add(new WeakReference(context));
        }
    }

    internal static ModOffRecord? OffRecordOf(string modId)
        => modId == Off ? new ModOffRecord("fault", "it broke last time", "1.0.0", Tick: 7, At: "") : null;

    internal static string[] WithWhatItNeeds(string modId) => modId switch
    {
        NeedsGood => [GoodOne, NeedsGood],
        WeatherOnDisk.Weather => [WeatherOnDisk.Contracts, WeatherOnDisk.Weather],
        _ => [modId],
    };

    internal string PathOf(string modId) => Path.Combine(_mods.Root, modId);

    internal void CopyFixture(string name) => _mods.CopyFixture(name);

    internal void CopyTheWeather()
    {
        CopyFixture("dualfrontier.weather.contracts");
        CopyFixture("DualFrontier.Mod.Weather");
    }

    internal void CopyTheShippedMods()
    {
        CopyTheWeather();
        foreach (string directory in Directory.GetDirectories(Path.GetDirectoryName(Sharing.TestModPaths.Of("any"))!))
        {
            string name = Path.GetFileName(directory);
            if (name.StartsWith("DualFrontier.Mod.Vanilla.", StringComparison.Ordinal)
                || name.StartsWith("dualfrontier.vanilla.", StringComparison.Ordinal))
            {
                CopyFixture(name);
            }
        }
    }

    /// <summary>
    /// Writes a mod for each way to go wrong, and those that go well. Returns the wrong ones, each with the kind of
    /// reason for which a scene leaves it out.
    /// </summary>
    internal IReadOnlyDictionary<string, string> WriteOneModOfEachKind()
    {
        CopyTheWeather();
        Write(GoodOne, typeof(QuietEntry), typeof(BusySystem));
        Write(GoodTwo, typeof(QuietEntry), typeof(BusySystem));
        Write(NeedsGood, typeof(QuietEntry), [typeof(BusySystem)], needs: GoodOne);
        CopyFixture(BadLibrary);

        var wrong = new Dictionary<string, string>
        {
            ["tests.bad.manifest"] = ModLeftOut.Refused,
            ["tests.bad.nofile"] = ModLeftOut.Refused,
            ["tests.bad.noise"] = ModLeftOut.Refused,
            ["tests.bad.constructor"] = ModLeftOut.Refused,
            ["tests.bad.check"] = ModLeftOut.Refused,
            ["tests.bad.entry"] = ModLeftOut.Refused,
            [NeededBad] = ModLeftOut.Refused,
            [Seeder] = ModLeftOut.Refused,
            [Nameless] = ModLeftOut.Refused,
            [NeedsBad] = ModLeftOut.NeedsAnother,
            [NeedsBadLibrary] = ModLeftOut.NeedsAnother,
            [Off] = ModLeftOut.Off,
            [Gone] = ModLeftOut.NotOnDisk,
        };
        TestManifest.Write(PathOf("tests.bad.manifest"), "tests.bad.manifest", more: "\"apiVersion\": \"^99.0.0\"");
        TestManifest.Write(PathOf("tests.bad.nofile"), "tests.bad.nofile");
        TestManifest.Write(PathOf("tests.bad.noise"), "tests.bad.noise");
        File.WriteAllText(Path.Combine(PathOf("tests.bad.noise"), "tests.bad.noise.dll"), "no assembly");
        Write("tests.bad.constructor", typeof(EntryThatCannotBeMade));
        Write("tests.bad.check", typeof(QuietEntry), [typeof(BusySystem)], needs: null, more: "\"replaces\": [\"No.Such.System\"]");
        TestManifest.Write(PathOf("tests.bad.entry"), "tests.bad.entry");
        new WrittenAssembly("tests.bad.entry").WithEntryPoint("tests.bad.entry.Entry", throwsInInitialize: true)
            .SaveTo(PathOf("tests.bad.entry"));

        // The first of the two has written into the world and to the screen when the second one throws.
        Write(NeededBad, typeof(QuietEntry), typeof(BusySystem), typeof(SystemThatCannotStart));
        Write(Seeder, typeof(EntryWithABadSeeder), typeof(BusySystem));
        Write(Nameless, typeof(QuietEntry), typeof(ReadsTheHenAndWritesTheEgg), typeof(ReadsTheEggAndWritesTheHen));
        Write(NeedsBad, typeof(QuietEntry), [typeof(BusySystem)], needs: NeededBad);
        Write(NeedsBadLibrary, typeof(QuietEntry), [typeof(BusySystem)], needs: BadLibrary);
        Write(Off, typeof(QuietEntry), typeof(BusySystem));
        return wrong;
    }

    internal void Write(string modId, Type entry, params Type[] systems) => Write(modId, entry, systems, needs: null);

    /// <summary>Writes a mod whose classes derive from the given ones and add nothing to them.</summary>
    internal void Write(string modId, Type entry, Type[] systems, string? needs, string more = "")
    {
        string needed = needs is null ? "" : $"\"dependencies\": [{{ \"id\": \"{needs}\" }}]";
        TestManifest.Write(PathOf(modId), modId, more: needed + (needed.Length > 0 && more.Length > 0 ? ", " : "") + more);
        var assembly = new PersistedAssemblyBuilder(new AssemblyName(modId), typeof(object).Assembly);
        ModuleBuilder module = assembly.DefineDynamicModule(modId);
        module.DefineType($"{modId}.{entry.Name}", TypeAttributes.Public, entry).CreateType();
        foreach (Type system in systems)
        {
            TypeBuilder type = module.DefineType($"{modId}.{system.Name}", TypeAttributes.Public, system);
            var access = system.GetCustomAttribute<SystemAccessAttribute>()!;
            type.SetCustomAttribute(new CustomAttributeBuilder(
                typeof(SystemAccessAttribute).GetConstructors().Single(), [access.Reads, access.Writes]));
            type.SetCustomAttribute(new CustomAttributeBuilder(
                typeof(TickRateAttribute).GetConstructor([typeof(int)])!, [TickRates.REALTIME]));
            type.CreateType();
        }
        assembly.Save(Path.Combine(PathOf(modId), modId + ".dll"));
    }

    internal EngineSession Start(
        PresentationBridge bridge, string[]? chosen = null, Func<string, ModOffRecord?>? offRecordOf = null,
        ShutdownTransactionHooks? hooks = null, params string[] rootMods)
        => EngineComposer.CreateSession(
            bridge, rootMods.Length == 0 ? _manifest : _manifest with { RootMods = rootMods }, Root, hooks, chosen, offRecordOf);

    /// <summary>One scene from its start to its end. Nothing of it is held by the answer.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal PlayedScene Play(int ticks, string[] chosen, Func<string, ModOffRecord?>? offRecordOf = null)
    {
        var bridge = new PresentationBridge();
        EngineSession session = Start(bridge, chosen, offRecordOf);
        StartReport start = session.Start;
        SimulationWork<SimulationState> pause = session.Loop.Post(session.Loop.PauseForBridge);
        SimulationWork<string> play = session.Loop.Post(() =>
        {
            session.Loop.Step(ticks).TicksRun.Should().Be(ticks);
            return StateOf(session);
        });
        session.Loop.Start();
        LoopHarness.Answer(pause);
        string world = LoopHarness.Answer(play);
        string mods = string.Join(", ", RunningIn(session).Except(_manifest.RootMods).Order(StringComparer.Ordinal));
        session.Health.Kind.Should().Be(EngineHealthKind.Normal);

        SessionEnd end = session.Close();

        end.Warnings.Should().BeEmpty();
        end.ModsThatKeptTheirMemory.Should().BeEmpty();
        var told = new List<string>();
        bridge.DrainCommands(command => told.Add(command.ToString()!));
        told.Sort(StringComparer.Ordinal);
        return new PlayedScene(
            mods,
            string.Join(", ", start.LeftOut.Select(mod => $"{mod.ModId} {mod.Kind}")),
            string.Join(", ", start.CameAlong),
            world + string.Join('\n', told));
    }

    internal static IMod InstanceOf(EngineSession session, string modId)
        => PipelineOf(session).GetActiveModForTests(modId)!.Instance;

    internal static AssemblyLoadContext SharedContextOf(EngineSession session)
        => Field<SharedModLoadContext>(PipelineOf(session), "_sharedAlc");

    private static ModIntegrationPipeline PipelineOf(EngineSession session)
        => Field<ModIntegrationPipeline>(session, "_pipeline");

    private static T Field<T>(object owner, string name)
        => (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    internal static List<string> RunningIn(EngineSession session)
    {
        ModIntegrationPipeline pipeline = PipelineOf(session);
        return pipeline.GetActiveMods().Concat(pipeline.GetSharedMods()).Select(mod => mod.ModId).ToList();
    }

    /// <summary>
    /// The load contexts of all scenes so far are gone, and the native side is as a new process has it.
    /// </summary>
    internal void NothingIsLeft(string at)
    {
        for (int i = 0; i < 100 && NamesOfTheLiving().Count > 0; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        NamesOfTheLiving().Should().BeEmpty(at);
        _contexts.Clear();
        PipelineSlotInterop.GetDepth().Should().Be(0, at);
        ModUnloadInterop.IsSimPaused().Should().BeTrue(at);
        SystemGraphInterop.SystemCount.Should().Be(0, at);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private List<string> NamesOfTheLiving()
    {
        var names = new List<string>();
        foreach (WeakReference context in _contexts)
        {
            if (context.Target is AssemblyLoadContext living)
                names.Add(living.Name ?? "?");
        }
        return names;
    }

    /// <summary>Every component of every entity, field by field. For work that the loop runs.</summary>
    private static string StateOf(EngineSession session)
    {
        session.OpenProbe().TryGetWorld(out NativeWorld? world).Should().BeTrue();
        ComponentTypeRegistry registry = world!.Registry!;
        var text = new StringBuilder().Append("entities ").Append(world.EntityCount).Append('\n');
        MethodInfo append = typeof(ScenesOnDisk).GetMethod(nameof(Append), BindingFlags.Static | BindingFlags.NonPublic)!;
        foreach (Type type in AssemblyLoadContext.All.SelectMany(context => context.Assemblies)
                     .Where(assembly => !assembly.IsDynamic && assembly.GetName().Name!.StartsWith("DualFrontier.", StringComparison.Ordinal))
                     .SelectMany(TypesOf)
                     .Where(type => type.IsValueType && registry.TryGetCachedId(type, out _))
                     .OrderBy(type => type.FullName, StringComparer.Ordinal))
        {
            append.MakeGenericMethod(type).Invoke(null, [world, text]);
        }
        return text.ToString();
    }

    private static Type[] TypesOf(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.OfType<Type>().ToArray();
        }
    }

    private static void Append<T>(NativeWorld world, StringBuilder text) where T : unmanaged
    {
        using SpanLease<T> lease = world.AcquireSpan<T>();
        FieldInfo[] fields = typeof(T).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(field => field.FieldType.IsPrimitive || field.FieldType.IsEnum).ToArray();
        var rows = new SortedDictionary<int, string>();
        for (int i = 0; i < lease.Count; i++)
        {
            object value = lease.Span[i];
            rows.Add(
                lease.Indices[i],
                $"{lease.Versions[i]} {string.Join(' ', fields.Select(field => $"{field.Name}={field.GetValue(value)}"))}");
        }
        text.Append(typeof(T).FullName).Append('\n');
        foreach (KeyValuePair<int, string> row in rows)
            text.Append(row.Key).Append(':').Append(row.Value).Append('\n');
    }

    /// <summary>Registers every system of its assembly.</summary>
    public abstract class QuietEntry : IMod
    {
        public virtual void Initialize(IModApi api)
        {
            MethodInfo register = typeof(IModApi).GetMethods()
                .Single(method => method.Name == nameof(IModApi.RegisterSystem) && method.GetParameters().Length == 0);
            foreach (Type system in GetType().Assembly.GetTypes().Where(typeof(ISimulationSystem).IsAssignableFrom)
                         .OrderBy(type => type.Name, StringComparer.Ordinal))
            {
                register.MakeGenericMethod(system).Invoke(api, null);
            }
        }

        public virtual void Unload() { }
    }

    public abstract class EntryThatCannotBeMade : QuietEntry
    {
        protected EntryThatCannotBeMade() => throw new InvalidOperationException("it cannot be made");
    }

    public abstract class EntryWithABadSeeder : QuietEntry
    {
        public override void Initialize(IModApi api)
        {
            base.Initialize(api);
            api.RegisterWorldSeeder(context =>
            {
                context.ShowEntitySprite(context.CreateEntity(), 3f, 3f);
                throw new InvalidOperationException("the seed is bad");
            });
        }
    }

    /// <summary>
    /// Makes an entity at its start and one in every fifth tick, and shows each. Not in the first tick: the Weather makes
    /// one there, the systems of a phase run at the same time, and the ids go to whoever comes first.
    /// </summary>
    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    public abstract class BusySystem : ISimulationSystem
    {
        public virtual void Initialize(ISystemContext context)
            => context.ShowEntitySprite(context.CreateEntity(), 1f, 1f);

        public void Tick(ISystemContext context)
        {
            if (context.CurrentTick % 5 == 1)
                context.ShowEntitySprite(context.CreateEntity(), 2f, 2f);
        }

        public void OnDispose() { }
    }

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    public abstract class SystemThatCannotStart : ISimulationSystem
    {
        public void Initialize(ISystemContext context) => throw new InvalidOperationException("the system cannot start");

        public void Tick(ISystemContext context) { }

        public void OnDispose() { }
    }

    public struct Hen : Contracts.Core.IComponent { }

    public struct Egg : Contracts.Core.IComponent { }

    /// <summary>With the other one no order exists, and only the graph of all systems shows it.</summary>
    [SystemAccess(reads: new[] { typeof(Hen) }, writes: new[] { typeof(Egg) })]
    public abstract class ReadsTheHenAndWritesTheEgg : ISimulationSystem
    {
        public void Initialize(ISystemContext context) { }

        public void Tick(ISystemContext context) { }

        public void OnDispose() { }
    }

    [SystemAccess(reads: new[] { typeof(Egg) }, writes: new[] { typeof(Hen) })]
    public abstract class ReadsTheEggAndWritesTheHen : ISimulationSystem
    {
        public void Initialize(ISystemContext context) { }

        public void Tick(ISystemContext context) { }

        public void OnDispose() { }
    }
}
