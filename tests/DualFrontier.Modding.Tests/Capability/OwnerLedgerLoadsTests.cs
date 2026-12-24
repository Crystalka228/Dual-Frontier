using System.Linq;
using System.Reflection;
using AwesomeAssertions;
using DualFrontier.Core.Modding;
using DualFrontier.Events.Combat;
using Xunit;

namespace DualFrontier.Modding.Tests.Capability;

/// <summary>
/// While a mod is exchanged, two loads of it are in the ledger under one owner, and the one that leaves is
/// hidden: it neither answers for others nor stands in the way of a newcomer, and it still owns its own types.
/// </summary>
public sealed class OwnerLedgerLoadsTests
{
    private const string Weather = "mod.weather";

    private static readonly Assembly EarlierAssembly = typeof(TestPublishEvent).Assembly;
    private static readonly string EarlierType = typeof(TestPublishEvent).FullName!;
    private static readonly Assembly LaterAssembly = typeof(DeathEvent).Assembly;
    private static readonly string LaterType = typeof(DeathEvent).FullName!;

    private readonly KernelCapabilityRegistry _ledger = new();

    [Fact]
    public void TwoLoadsOfAnOwner_AreKeptApart()
    {
        _ledger.RegisterOwner(Weather, 1, EarlierAssembly);
        _ledger.RegisterOwner(Weather, 2, LaterAssembly);

        _ledger.Owns(Weather, 1, EarlierType).Should().BeTrue();
        _ledger.Owns(Weather, 1, LaterType).Should().BeFalse();
        _ledger.Owns(Weather, 2, LaterType).Should().BeTrue();
        _ledger.Owns(Weather, 2, EarlierType).Should().BeFalse();
        _ledger.Owns(Weather, 3, LaterType).Should().BeFalse();
        _ledger.Owns(Weather, EarlierType).Should().BeTrue("the question without a load asks every load");
        _ledger.Owns(Weather, LaterType).Should().BeTrue();
    }

    [Fact]
    public void AHiddenLoad_NeitherProvidesNorOwns_ButStillOwnsItsOwn()
    {
        _ledger.RegisterOwner(Weather, 1, EarlierAssembly);
        _ledger.RegisterOwner(Weather, 2, LaterAssembly);

        _ledger.Hide(Weather, 1);
        _ledger.RegisterOwner(Weather, 1, EarlierAssembly);

        _ledger.Provides($"{Weather}.publish:{EarlierType}").Should().BeFalse();
        _ledger.Capabilities.Should().NotContain($"{Weather}.publish:{EarlierType}");
        _ledger.Owns(Weather, EarlierType).Should().BeFalse();
        _ledger.OwnerOf(EarlierType).Should().BeNull();
        _ledger.Owns(Weather, 1, EarlierType).Should().BeTrue("the gate of that load asks for its own types");
        _ledger.Provides($"{Weather}.publish:{LaterType}").Should().BeTrue();
        _ledger.Owns(Weather, LaterType).Should().BeTrue();
    }

    /// <summary>The usual exchange: both loads register the same names.</summary>
    [Fact]
    public void ATokenOfTwoLoads_IsProvidedWhileOneOfThemIsShown()
    {
        string token = $"{Weather}.publish:{EarlierType}";
        _ledger.RegisterOwner(Weather, 1, EarlierAssembly);
        _ledger.Hide(Weather, 1);
        _ledger.RegisterOwner(Weather, 2, EarlierAssembly);
        _ledger.Provides(token).Should().BeTrue();

        _ledger.RemoveOwner(Weather, 2);
        _ledger.Provides(token).Should().BeFalse("only the hidden load is left");

        _ledger.Show(Weather, 1);
        _ledger.Provides(token).Should().BeTrue();
    }

    [Fact]
    public void ShownAgain_ItAnswersAsBefore()
    {
        _ledger.RegisterOwner("kernel", EarlierAssembly);
        _ledger.RegisterOwner(Weather, 1, LaterAssembly);
        string[] before = _ledger.Capabilities.Order().ToArray();

        _ledger.Hide(Weather, 1);
        _ledger.Capabilities.Should().HaveCountLessThan(before.Length);
        _ledger.ProvidesKernel($"kernel.publish:{EarlierType}").Should().BeTrue();
        _ledger.Show(Weather, 1);

        _ledger.Capabilities.Order().Should().Equal(before);
        _ledger.Owns(Weather, LaterType).Should().BeTrue();
        _ledger.OwnerOf(LaterType).Should().Be(Weather);
    }

    [Fact]
    public void OwnerOf_PassesOverAHiddenOwner()
    {
        _ledger.RegisterOwner("mod.out", 1, EarlierAssembly);
        _ledger.RegisterOwner("mod.in", 2, EarlierAssembly);
        _ledger.OwnerOf(EarlierType).Should().Be("mod.out");

        _ledger.Hide("mod.out", 1);

        _ledger.OwnerOf(EarlierType).Should().Be("mod.in");
    }

    [Fact]
    public void RemovingOneLoad_LeavesTheOther()
    {
        _ledger.RegisterOwner(Weather, 1, EarlierAssembly);
        _ledger.RegisterOwner(Weather, 2, EarlierAssembly);
        string[] before = _ledger.Capabilities.Order().ToArray();

        _ledger.RemoveOwner(Weather, 1);

        _ledger.Capabilities.Order().Should().Equal(before);
        _ledger.Owns(Weather, 1, EarlierType).Should().BeFalse();
        _ledger.Owns(Weather, 2, EarlierType).Should().BeTrue();
        _ledger.OwnerOf(EarlierType).Should().Be(Weather);
    }

    [Fact]
    public void RemovingAnOwner_TakesEveryLoad_AlsoAHiddenOne()
    {
        _ledger.RegisterOwner(Weather, 1, EarlierAssembly);
        _ledger.RegisterOwner(Weather, 2, LaterAssembly);
        _ledger.Hide(Weather, 1);

        _ledger.RemoveOwner(Weather);

        _ledger.Capabilities.Should().BeEmpty();
        _ledger.Owns(Weather, 1, EarlierType).Should().BeFalse();
        _ledger.Owns(Weather, 2, LaterType).Should().BeFalse();
    }

    [Fact]
    public void HidingShowingAndRemoving_ALoadThatIsNotThere_ChangeNothing()
    {
        _ledger.RegisterOwner(Weather, 1, EarlierAssembly);
        string[] before = _ledger.Capabilities.Order().ToArray();

        _ledger.Hide(Weather, 2);
        _ledger.Show(Weather, 2);
        _ledger.RemoveOwner(Weather, 2);
        _ledger.Hide("mod.never.registered", 1);
        _ledger.Show("mod.never.registered", 1);

        _ledger.Capabilities.Order().Should().Equal(before);
        _ledger.OwnerOf(EarlierType).Should().Be(Weather);
    }
}
