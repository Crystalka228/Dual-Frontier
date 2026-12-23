using DualFrontier.Contracts.Core;
using DualFrontier.Core.Bus;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Core.Tests.Bus;

public sealed record ParityProbeEvent(int Value) : IEvent;

/// <summary>
/// The <see cref="IGameServices"/> getters are names over ONE <see cref="DomainEventBus"/>
/// (EVENT_BUS section 1). Delivery is type-keyed, so an event subscribed through one getter is
/// delivered when published through the same getter or through the other one.
/// </summary>
public sealed class UnifiedBusParityTests
{
    [Fact]
    public void SameGetterDelivery_IsPreserved()
    {
        var services = new GameServices();
        ParityProbeEvent? received = null;
        services.Pawns.Subscribe<ParityProbeEvent>(e => received = e);

        services.Pawns.Publish(new ParityProbeEvent(7));

        received.Should().NotBeNull("a getter delivers what was published through it");
        received!.Value.Should().Be(7);
    }

    [Fact]
    public void EventSubscribedViaOneGetter_IsDeliveredViaAnotherGetter()
    {
        var services = new GameServices();
        ParityProbeEvent? received = null;
        services.Inventory.Subscribe<ParityProbeEvent>(e => received = e);

        // Published through the OTHER getter: it must reach the same subscriber table.
        services.Pawns.Publish(new ParityProbeEvent(42));

        received.Should().NotBeNull("both getters route to the same dispatch");
        received!.Value.Should().Be(42);
    }
}
