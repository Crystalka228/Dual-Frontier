using System;
using System.IO;
using System.Reflection;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Sdk;
using DualFrontier.Core.Modding;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// What the author of a mod reads when code of the mod threw: the type and the text of his own exception and
/// of what caused it, and not that of a wrapper around it.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class ExceptionTextTests
{
    [Fact]
    public void AnException_IsItsTypeAndItsText()
        => ExceptionText.Describe(new FileNotFoundException("no such file"))
            .Should().Be("System.IO.FileNotFoundException: no such file");

    [Fact]
    public void TheWrappersOfReflection_AreLookedThrough()
        => ExceptionText.Describe(new TargetInvocationException(new TargetInvocationException(new FormatException("bad"))))
            .Should().Be("System.FormatException: bad");

    [Fact]
    public void TheCauses_FollowOnOneLine_AsFarAsThreeDeep()
    {
        var fourth = new FormatException("four");
        var third = new FormatException("three", fourth);
        var second = new TargetInvocationException(new FileNotFoundException("two\nlines", third));
        var first = new InvalidOperationException("one\r\nmore", second);

        ExceptionText.Describe(new NotSupportedException("top\n", first)).Should().Be(
            "System.NotSupportedException: top" +
            " -- caused by System.InvalidOperationException: one more" +
            " -- caused by System.IO.FileNotFoundException: two lines" +
            " -- caused by System.FormatException: three");
    }

    /// <summary>What lies behind the cause that is not repeated still follows.</summary>
    [Fact]
    public void ACauseThatTheOuterTextHolds_IsNotRepeated()
    {
        var inner = new FormatException("bad", new NotSupportedException("why"));

        ExceptionText.Describe(new InvalidOperationException("reading failed: bad", inner)).Should().Be(
            "System.InvalidOperationException: reading failed: bad -- caused by System.NotSupportedException: why");
    }

    [Fact]
    public void ACauseWhoseTextIsPartOfAWord_IsNamed()
        => ExceptionText.Describe(new InvalidOperationException("mod 12 failed", new FormatException("1")))
            .Should().Be("System.InvalidOperationException: mod 12 failed -- caused by System.FormatException: 1");

    /// <summary>The text of an exception can be code of a mod, and that code can fail too.</summary>
    [Fact]
    public void ATextThatCannotBeRead_IsSaidToBeSo_WhereverItStands()
    {
        var broken = new BrokenText();
        string told = $"{typeof(BrokenText)}: (its text cannot be read)";

        ExceptionText.Describe(broken).Should().Be(told);
        ExceptionText.Describe(new InvalidOperationException("outer", broken)).Should().Be(
            $"System.InvalidOperationException: outer -- caused by {told}");
        ExceptionText.Describe(new AggregateException(broken, new FormatException("a2"))).Should()
            .Contain($"caused by {told}").And.EndWith("caused by System.FormatException: a2");
        ExceptionText.Describe(new NoText()).Should().Be($"{typeof(NoText)}: ");
    }

    [Fact]
    public void AnAggregate_GivesTheTypesOfItsFirstCauses()
        => ExceptionText.Describe(new AggregateException(
                new FormatException("a1"), new NotSupportedException("a2"), new FormatException("a3"),
                new FormatException("a4"), new FormatException("a5")))
            .Should().Be(
                "System.AggregateException: One or more errors occurred." +
                " -- caused by System.FormatException: a1" +
                " -- caused by System.NotSupportedException: a2" +
                " -- caused by System.FormatException: a3 -- and 2 more");

    [Fact]
    public void ATypeInitializer_IsNamedWithItsReason()
        => ExceptionText.Describe(new TypeInitializationException("Some.Type", new FormatException("bad")))
            .Should().Contain("'Some.Type'").And.EndWith("System.FormatException: bad");

    /// <summary>The engine constructs the system by reflection, inside the <c>Initialize</c> of the mod.</summary>
    [Fact]
    public void ASystemWhoseConstructorThrows_IsReportedWithTheExceptionOfTheConstructor()
    {
        using var h = new ApplyHarness();

        PipelineResult result = h.Apply(h.Add("tests.text.system", api => api.RegisterSystem<ThrowingSystem>()));

        result.Errors.Should().ContainSingle().Which.Message
            .Should().EndWith("System.NotSupportedException: the constructor of the system threw");
    }

    private sealed class BrokenText : Exception
    {
        public override string Message => throw new NullReferenceException();
    }

    private sealed class NoText : AggregateException
    {
        public override string Message => null!;
    }

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(1)]
    private sealed class ThrowingSystem : ISimulationSystem
    {
        public ThrowingSystem() => throw new NotSupportedException("the constructor of the system threw");

        public void Initialize(ISystemContext context) { }

        public void Tick(ISystemContext context) { }

        public void OnDispose() { }
    }
}
