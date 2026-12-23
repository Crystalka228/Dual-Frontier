using System;
using System.Linq;
using AwesomeAssertions;
using DualFrontier.Core.Randomness;
using Xunit;

namespace DualFrontier.Core.Tests.Randomness;

public sealed class RandomStreamTests
{
    // Published SplitMix64 outputs for these two seeds.
    [Theory]
    [InlineData(0UL, new ulong[]
    {
        0xE220A8397B1DCDAFUL, 0x6E789E6AA1B965F4UL, 0x06C45D188009454FUL,
        0xF88BB8A8724C81ECUL, 0x1B39896A51A8749BUL,
    })]
    [InlineData(1234567UL, new ulong[]
    {
        6457827717110365317UL, 3203168211198807973UL, 9817491932198370423UL,
        4593380528125082431UL, 16408922859458223821UL,
    })]
    public void Draws_match_the_SplitMix64_reference(ulong seed, ulong[] expected)
    {
        var stream = new RandomStream(seed);

        var actual = expected.Select(_ => stream.NextUInt64()).ToArray();

        actual.Should().Equal(expected);
    }

    [Theory]
    [InlineData(-5, 5, new[] { -2, -4, 0, -3, 3 })]
    [InlineData(int.MinValue, int.MaxValue, new[] { -643903465, -1401687932, 138329317 })]
    public void Bounded_draws_scale_one_draw_each_into_the_range(int min, int max, int[] expected)
    {
        var stream = new RandomStream(1234567UL);

        var actual = expected.Select(_ => stream.NextInt(min, max)).ToArray();

        actual.Should().Equal(expected);
    }

    [Fact]
    public void Bounded_draws_reach_every_value_of_a_small_range_and_none_outside_it()
    {
        var stream = new RandomStream(99UL);

        var seen = Enumerable.Range(0, 1000).Select(_ => stream.NextInt(3, 7)).Distinct().Order().ToArray();

        seen.Should().Equal(3, 4, 5, 6);
    }

    [Theory]
    [InlineData(4, 4)]
    [InlineData(5, 4)]
    public void An_empty_range_is_refused(int min, int max)
    {
        Action draw = () => new RandomStream(1UL).NextInt(min, max);

        draw.Should().Throw<ArgumentOutOfRangeException>();
    }
}
