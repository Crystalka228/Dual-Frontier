using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using AwesomeAssertions;
using DualFrontier.Analyzers.Rules;
using Xunit;

namespace DualFrontier.Analyzers.Tests;

/// <summary>A walk of an analyzer rule ends whatever the code looks like.</summary>
public sealed class WalkTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    [Fact]
    public void AChain_GivesEachLink_AndNothingForNull()
    {
        Walk.Chain("abc", s => s.Length > 1 ? s.Substring(1) : null, None).Should().Equal("abc", "bc", "c");
        Walk.Chain<string>(null, s => s, None).Should().BeEmpty();
    }

    [Fact]
    public void AChainThatComesBackToItself_EndsAtTheLimit()
    {
        int given = 0;
        Action walk = () => given = Walk.Chain("a", s => s, None, limit: 50).Select((_, i) => given = i + 1).Last();

        walk.Should().Throw<InvalidOperationException>().WithMessage("*limit of 50 steps*");
        given.Should().Be(50);
    }

    [Fact]
    public void AGraphWithACycle_GivesEachNodeOnce()
        => Walk.Graph(0, n => [(n + 1) % 5, n], EqualityComparer<int>.Default, None).Should().Equal(0, 1, 2, 3, 4);

    /// <summary>Two ways out of each of forty nodes: as many paths as no memory holds, and forty-one nodes.</summary>
    [Fact]
    public void AGraphWithManyPaths_IsWalkedByNodes_NotByPaths()
        => Walk.Graph(0, n => n < 40 ? [n + 1, n + 1] : [], EqualityComparer<int>.Default, None, limit: 80)
            .Should().HaveCount(41);

    [Fact]
    public void AGraphWithoutEnd_StopsAtTheLimit()
    {
        Action deep = () => Walk.Graph(0, n => [n + 1], EqualityComparer<int>.Default, None, limit: 100).Count();
        Action wide = () => Walk.Graph(0, _ => Endless(), EqualityComparer<int>.Default, None, limit: 100).Count();

        deep.Should().Throw<InvalidOperationException>().WithMessage("*limit of 100 steps*");
        wide.Should().Throw<InvalidOperationException>("the links of one node can be without end as well");

        static IEnumerable<int> Endless()
        {
            for (int i = 1; ; i++)
                yield return i;
        }
    }

    /// <summary>With the limit a rule gets by default, a graph without end costs megabytes and not the machine.</summary>
    [Fact]
    public void AGraphWithoutEnd_CostsLittleMemory()
    {
        Action walk = () => Walk.Graph(0, n => [n * 2 + 1, n * 2 + 2], EqualityComparer<int>.Default, None).Count();
        long before = GC.GetAllocatedBytesForCurrentThread();

        walk.Should().Throw<InvalidOperationException>();

        (GC.GetAllocatedBytesForCurrentThread() - before).Should().BeLessThan(64L * 1024 * 1024);
    }

    [Fact]
    public void ACancelledBuild_StopsBoth()
    {
        var cancelled = new CancellationToken(canceled: true);
        Action chain = () => Walk.Chain("a", s => s, cancelled).Count();
        Action graph = () => Walk.Graph(0, n => [n + 1], EqualityComparer<int>.Default, cancelled).Count();

        chain.Should().Throw<OperationCanceledException>();
        graph.Should().Throw<OperationCanceledException>();
    }
}
