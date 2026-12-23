using System;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using AwesomeAssertions;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Sdk;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Interop.DevBridge;
using Xunit;

/// <summary>Its full name is the last part of the name of another component.</summary>
internal struct BridgeProbeWithoutNamespace : IComponent { }

namespace DualFrontier.DevBridge.Tests.Bridge
{
    /// <summary>Components by name: which one a name means, which entities hold it, and its fields as JSON.</summary>
    public sealed class ComponentTests
    {
        private const string Prefix = "DualFrontier.DevBridge.Tests.Bridge.";

        [Fact]
        public void AComponentIsRead_FieldByField()
        {
            EntityId entity = default;
            using var engine = new EngineFixture(prepare: e =>
            {
                entity = e.World.CreateEntity();
                var value = new Everything(privateNumber: 11)
                {
                    Flag = true,
                    Signed = long.MinValue,
                    Unsigned = ulong.MaxValue,
                    Letter = '\u0436',
                    Fraction = 0.1f,
                    NotANumber = float.NaN,
                    Huge = double.NegativeInfinity,
                    Kind = Shade.Dark,
                    Unnamed = (Shade)9,
                    Inner = new Pair { Left = 1, Right = 2 },
                    Property = 5,
                    Target = new EntityId(3, 4),
                    NoTarget = null,
                    SomeTarget = new EntityId(5, 6),
                    Name = e.World.InternHandle("\u0416an \"A\""),
                    NoName = default,
                    Title = e.World.InternString("title"),
                    Map = e.World.CreateMap<int, int>(),
                    Path = e.World.CreateCompositeHandle<Pair>(),
                };
                value.Row[0] = new Pair { Left = 7, Right = 8 };
                value.Row[1] = new Pair { Left = 9, Right = 10 };
                unsafe { value.Bytes[0] = 1; value.Bytes[2] = 3; }
                e.World.AddComponent(entity, value);
            });
            using ToolClient tool = engine.Attach();

            ToolClient.Reply reply = tool.Read(Pack(entity), "Everything");

            reply.Text.Should().Be("""
                {"entity":{"index":1,"version":0},"component":"DualFrontier.DevBridge.Tests.Bridge.Everything","owner":"kernel","fields":{
                "Flag":true,"Signed":-9223372036854775808,"Unsigned":18446744073709551615,"Letter":"ж","Fraction":0.1,
                "NotANumber":"NaN","Huge":"-Infinity","Kind":"Dark","Unnamed":"9","Inner":{"Left":1,"Right":2},"Property":5,
                "Target":{"index":3,"version":4},"NoTarget":null,"SomeTarget":{"index":5,"version":6},"Name":"Жan \"A\"",
                "NoName":"","Title":"title","Map":{"handle":1},"Path":{"handle":1},"Row":[{"Left":7,"Right":8},{"Left":9,"Right":10}],
                "Bytes":[1,0,3],"_privateNumber":11}}
                """.ReplaceLineEndings(""));
            reply.Status.Should().Be(DevBridgeStatus.Ok);
        }

        [Fact]
        public void AName_MeansTheFullNameFirst_ThenAnEndThatFitsOnlyOne()
        {
            EntityId entity = default;
            using var engine = new EngineFixture(prepare: e =>
            {
                entity = e.World.CreateEntity();
                e.World.AddComponent(entity, new Marked());
                e.World.AddComponent(entity, new Holder.Marked());
                e.World.AddComponent(entity, new Holder.Alone());
                e.World.AddComponent(entity, new BridgeProbeWithoutNamespace());
                e.World.AddComponent(entity, new Holder.BridgeProbeWithoutNamespace());
            });
            using ToolClient tool = engine.Attach();
            ulong id = Pack(entity);

            NameOf(tool.Read(id, Prefix + "Marked")).Should().Be(Prefix + "Marked");
            NameOf(tool.Read(id, "Holder+Marked")).Should().Be(Prefix + "Holder+Marked");
            NameOf(tool.Read(id, "Alone")).Should().Be(Prefix + "Holder+Alone");
            NameOf(tool.Read(id, "BridgeProbeWithoutNamespace")).Should().Be("BridgeProbeWithoutNamespace");
            ToolClient.Reply several = tool.Read(id, "Marked");
            several.Status.Should().Be(DevBridgeStatus.ErrInvalidArgument);
            several.Text.Should().Contain("Holder+Marked");
            tool.Query("Marked").Status.Should().Be(DevBridgeStatus.ErrInvalidArgument);
            foreach (string unknown in new[] { "lone", "alone", "", ".Alone", "Marked+" })
            {
                tool.Read(id, unknown).Status.Should().Be(DevBridgeStatus.CondNotFound, unknown);
                tool.Query(unknown).Status.Should().Be(DevBridgeStatus.CondNotFound, unknown);
            }
        }

        [Fact]
        public void ADeadEntity_AnOldVersion_AndAnEntityWithoutTheComponent_AreNotFound()
        {
            EntityId dead = default;
            EntityId without = default;
            using var engine = new EngineFixture(prepare: e =>
            {
                dead = e.World.CreateEntity();
                without = e.World.CreateEntity();
                e.World.AddComponent(dead, new Marked { Value = 1 });
                e.World.DestroyEntity(dead);
            });
            using ToolClient tool = engine.Attach();

            tool.Read(Pack(dead), "Marked").Status.Should().Be(DevBridgeStatus.CondNotFound);
            tool.Read(Pack(without), "Marked").Status.Should().Be(DevBridgeStatus.CondNotFound);
            tool.Read(Pack(without with { Version = 8 }), "Marked").Status.Should().Be(DevBridgeStatus.CondNotFound);
        }

        /// <summary>The storage order is the order of adding, and a dead entity keeps its row.</summary>
        [Fact]
        public void TheHoldersOfAComponent_AreTheLivingOnesByRisingIndex()
        {
            var ids = new EntityId[5];
            using var engine = new EngineFixture(prepare: e =>
            {
                for (int i = 0; i < ids.Length; i++)
                    ids[i] = e.World.CreateEntity();
                foreach (int i in new[] { 4, 0, 3, 1 })
                    e.World.AddComponent(ids[i], new Marked());
                e.World.DestroyEntity(ids[3]);
            });
            using ToolClient tool = engine.Attach();
            ulong[] living = [Pack(ids[0]), Pack(ids[1]), Pack(ids[4])];

            tool.Query("Marked").AsEntities().Should().BeEquivalentTo((living, 3u), o => o.WithStrictOrdering());
            tool.Query("Marked", offset: 1, limit: 1).AsEntities().Entities.Should().Equal(living[1]);
            tool.Query("Marked", offset: 9).AsEntities().Should().BeEquivalentTo((Array.Empty<ulong>(), 3u));
            tool.Query("Marked", limit: 0).AsEntities().Should().BeEquivalentTo((Array.Empty<ulong>(), 3u));
            tool.Query("Marked").AsEntities().Entities.Should().Equal(tool.Ask(
                DevBridgeOp.WorldEntitiesWith,
                ToolClient.Bytes(new DevBridgeEntitiesWithRequest { TypeId = 1, Limit = 9 })).AsEntities().Entities);
            engine.OnSimulation(engine.World.ActiveSpanCount).Should().Be(0);
        }

        [Fact]
        public void TheList_HasTheNumbersOfTheStorage()
        {
            using var engine = new EngineFixture(prepare: e =>
            {
                e.World.Registry!.Register<Holder.Alone>();
                e.World.AddComponent(e.World.CreateEntity(), new Marked());
                e.World.AddComponent(e.World.CreateEntity(), new Marked());
            });
            using ToolClient tool = engine.Attach();

            tool.Ask(DevBridgeOp.ComponentList).Text.Should().Be(
                $$"""[{"id":1,"name":"{{Prefix}}Holder+Alone","owner":"kernel","size":1,"rows":0},""" +
                $$"""{"id":2,"name":"{{Prefix}}Marked","owner":"kernel","size":4,"rows":2}]""");
        }

        /// <summary>
        /// A registration that is taken back, as when a mod fails to load, leaves its number unused. So
        /// the last number is higher than the count.
        /// </summary>
        [Fact]
        public void ANumberThatWasGivenBack_HidesNoComponentBehindIt()
        {
            using var engine = new EngineFixture(prepare: e =>
            {
                e.World.Registry!.Register<Holder.Alone>();
                e.World.Registry!.Register<Holder.Marked>();
                e.World.Registry!.Register<Marked>();
                e.World.Registry!.RollbackRegistration(typeof(Holder.Alone), "kernel");
                e.World.Registry!.RollbackRegistration(typeof(Holder.Marked), "kernel");
            });
            using ToolClient tool = engine.Attach();

            tool.Ask(DevBridgeOp.ComponentList).Text.Should().Be(
                $$"""[{"id":3,"name":"{{Prefix}}Marked","owner":"kernel","size":4,"rows":0}]""");
        }

        /// <summary>
        /// Two mods may each have a component of one name. The second type is the same source in another
        /// load context, as it would be there.
        /// </summary>
        [Fact]
        public void TwoOwnersOfOneName_AreTwoComponents()
        {
            EntityId entity = default;
            using var engine = new EngineFixture(prepare: e =>
            {
                entity = e.World.CreateEntity();
                var context = new AssemblyLoadContext("another mod");
                Type other = context.LoadFromAssemblyPath(typeof(Marked).Assembly.Location).GetType(Prefix + "Marked")!;
                e.World.Registry!.Register(other, "mod.other");
                e.World.AddComponent(entity, new Marked());
            });
            using ToolClient tool = engine.Attach();

            tool.Ask(DevBridgeOp.ComponentList).Text.Should().Be(
                $$"""[{"id":1,"name":"{{Prefix}}Marked","owner":"mod.other","size":4,"rows":0},""" +
                $$"""{"id":2,"name":"{{Prefix}}Marked","owner":"kernel","size":4,"rows":1}]""");
            ToolClient.Reply read = tool.Read(Pack(entity), Prefix + "Marked");
            read.Status.Should().Be(DevBridgeStatus.ErrInvalidArgument);
            read.Text.Should().Contain("mod.other/").And.Contain("kernel/");
        }

        private static string? NameOf(ToolClient.Reply reply)
        {
            reply.Status.Should().Be(DevBridgeStatus.Ok, reply.Text);
            JsonElement json = reply.Json;
            return json.GetProperty("component").GetString();
        }

        private static ulong Pack(EntityId id) => ((ulong)(uint)id.Version << 32) | (uint)id.Index;
    }

    internal enum Shade : byte
    {
        Light,
        Dark,
    }

    internal struct Pair
    {
        public int Left;
        public int Right;
    }

    [InlineArray(2)]
    internal struct PairRow
    {
        private Pair _first;
    }

    internal unsafe struct Everything : IComponent
    {
        public bool Flag;
        public long Signed;
        public ulong Unsigned;
        public char Letter;
        public float Fraction;
        public float NotANumber;
        public double Huge;
        public Shade Kind;
        public Shade Unnamed;
        public Pair Inner;
        public int Property { get; set; }
        public EntityId Target;
        public EntityId? NoTarget;
        public EntityId? SomeTarget;
        public StringHandle Name;
        public StringHandle NoName;
        public InternedString Title;
        public NativeMap<int, int> Map;
        public CompositeHandle<Pair> Path;
        public PairRow Row;
        public fixed byte Bytes[3];
        private readonly int _privateNumber;

        public Everything(int privateNumber) => _privateNumber = privateNumber;

        // A property runs code; a reader that asks it shows more than the fields.
        public readonly int Computed => throw new InvalidOperationException($"{_privateNumber}");
    }

    internal struct Marked : IComponent
    {
        public int Value;
    }

    internal static class Holder
    {
        internal struct Marked : IComponent { }

        internal struct Alone : IComponent { }

        internal struct BridgeProbeWithoutNamespace : IComponent { }
    }
}
