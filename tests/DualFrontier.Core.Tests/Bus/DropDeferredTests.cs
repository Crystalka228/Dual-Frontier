using AwesomeAssertions;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Core.Bus;
using Xunit;

namespace DualFrontier.Core.Tests.Bus;

/// <summary>
/// The drop of queued events at shutdown (RESOURCE_OWNERSHIP_AND_LIFETIME section 4.1, S3): behind
/// the fence no handler may run, and the count is all that is left of the events.
/// </summary>
public sealed class DropDeferredTests
{
    [Fact]
    public void DropDeferred_CountsTheQueue_AndDeliversNothing()
    {
        var services = new GameServices();
        int delivered = 0;
        services.Pawns.Subscribe<Queued>(_ => delivered++);
        services.Pawns.Publish(new Queued());
        services.Pawns.Publish(new Queued());

        services.DropDeferred().Should().Be(2);
        services.FlushDeferred();

        delivered.Should().Be(0);
        services.DropDeferred().Should().Be(0);
    }

    [Fact]
    public void DropDeferred_KeepsTheSubscriptions()
    {
        var services = new GameServices();
        int delivered = 0;
        services.Pawns.Subscribe<Queued>(_ => delivered++);
        services.Pawns.Publish(new Queued());
        services.DropDeferred();

        services.Pawns.Publish(new Queued());
        services.FlushDeferred();

        delivered.Should().Be(1);
    }

    [Deferred]
    internal sealed record Queued : IEvent;
}
