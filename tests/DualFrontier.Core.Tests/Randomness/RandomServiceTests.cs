using System;
using System.Collections.Generic;
using AwesomeAssertions;
using DualFrontier.Contracts.Core;
using DualFrontier.Core.Bus;
using DualFrontier.Core.Randomness;
using Xunit;

namespace DualFrontier.Core.Tests.Randomness;

public sealed class RandomServiceTests
{
    private static readonly EntityId Pawn = new(3, 1);

    // Computed by an independent implementation of the derivation. A change here
    // changes what every existing world seed produces.
    [Theory]
    [InlineData(42, 7L, 3, 1, new ulong[]
    {
        0xEDC7121A05EA7536UL, 0x933C7A947CE1A53DUL, 0x7F3F57C82965AF02UL,
    })]
    [InlineData(-1, 0L, 0, 0, new ulong[]
    {
        0x92ECEFEB5CEC6080UL, 0x002DAFD2C2E0B28EUL, 0x3F45510897FC11A1UL,
    })]
    public void A_world_seed_a_system_a_tick_and_an_entity_fix_the_draws(
        int seed, long tick, int index, int version, ulong[] expected)
    {
        var service = new RandomService(seed, () => tick);

        RandomStream stream = service.Stream(typeof(object), new EntityId(index, version));

        new[] { stream.NextUInt64(), stream.NextUInt64(), stream.NextUInt64() }.Should().Equal(expected);
    }

    [Fact]
    public void Every_input_of_a_stream_changes_its_draws()
    {
        long tick = 10;
        var service = new RandomService(1, () => tick);

        var draws = new List<ulong>
        {
            First(service, typeof(object), Pawn),
            First(new RandomService(2, () => tick), typeof(object), Pawn),
            First(service, typeof(string), Pawn),
            First(service, typeof(object), new EntityId(4, 1)),
            First(service, typeof(object), new EntityId(3, 2)),
        };
        tick = 11;
        draws.Add(First(service, typeof(object), Pawn));

        draws.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void What_an_entity_draws_does_not_depend_on_who_drew_before_it()
    {
        var service = new RandomService(5, () => 100);
        var other = new EntityId(8, 1);

        ulong alone = First(service, typeof(object), Pawn);
        First(service, typeof(object), other);
        First(service, typeof(string), Pawn);
        ulong afterOthers = First(service, typeof(object), Pawn);

        afterOthers.Should().Be(alone);
    }

    [Fact]
    public void A_generic_type_is_refused_as_a_key()
    {
        var service = new RandomService(0, () => 0);
        Action draw = () => service.Stream(typeof(List<int>), Pawn);

        draw.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Opening_a_stream_and_drawing_from_it_allocates_nothing()
    {
        var service = new RandomService(3, static () => 1);
        ulong sink = First(service, typeof(RandomServiceTests), Pawn);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            RandomStream stream = service.Stream(typeof(RandomServiceTests), new EntityId(i, 1));
            sink ^= stream.NextUInt64();
            sink ^= (ulong)stream.NextInt(0, 200);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        allocated.Should().Be(0, "the draws folded to {0}", sink);
    }

    [Fact]
    public void The_session_services_key_draws_by_the_world_seed_and_tick_they_were_given()
    {
        long tick = 7;
        IGameServices services = new GameServices(42, () => tick);

        ulong draw = First(services.Random, typeof(object), Pawn);

        draw.Should().Be(0xEDC7121A05EA7536UL);
    }

    [Fact]
    public void Without_a_clock_the_session_services_move_on_with_each_flush()
    {
        var services = new GameServices();
        IGameServices exposed = services;

        ulong before = First(exposed.Random, typeof(object), Pawn);
        services.FlushDeferred();
        ulong after = First(exposed.Random, typeof(object), Pawn);

        after.Should().NotBe(before);
    }

    private static ulong First(RandomService service, Type system, EntityId entity)
        => service.Stream(system, entity).NextUInt64();
}
