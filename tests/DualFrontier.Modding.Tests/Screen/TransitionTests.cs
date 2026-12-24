using AwesomeAssertions;
using DualFrontier.Launcher.ModMenu;
using Xunit;

namespace DualFrontier.Modding.Tests.Screen;

/// <summary>A transition is a function of the time, and a short one.</summary>
public sealed class TransitionTests
{
    [Fact]
    public void ItGoesFromOneValueToTheOther_AndStaysThere()
    {
        var value = new Transition(10f, 0.1);
        value.At(5d).Should().Be(10f);
        value.Moves(5d).Should().BeFalse();

        value.GoTo(20f, now: 5d);

        value.At(5d).Should().Be(10f);
        value.Moves(5d).Should().BeTrue();
        value.At(5.05).Should().BeInRange(15f, 19.9f, "it is fast first");
        value.At(5.11).Should().Be(20f);
        value.At(1000d).Should().Be(20f);
        value.Moves(5.11).Should().BeFalse();
        value.At(5.02).Should().BeLessThan(value.At(5.04), "it does not go back, and the same time gives the same value");
    }

    /// <summary>A second press comes before the first way has ended.</summary>
    [Fact]
    public void ANewTarget_BeginsWhereTheValueIs()
    {
        var value = new Transition(0f, 0.1);
        value.GoTo(100f, now: 0d);
        float there = value.At(0.03);

        value.GoTo(0f, now: 0.03);

        value.At(0.03).Should().Be(there);
        value.At(0.14).Should().Be(0f);
    }

    [Fact]
    public void ALengthOfZero_TurnsItOff()
    {
        var value = new Transition(0f, 0d);

        value.GoTo(1f, now: 3d);

        value.At(3d).Should().Be(1f);
        value.Moves(3d).Should().BeFalse();
    }

    [Fact]
    public void NoneOfTheMenu_LastsLongerThanAPlayerWaits() => Transition.Seconds.Should().BeInRange(0d, 0.15);
}
