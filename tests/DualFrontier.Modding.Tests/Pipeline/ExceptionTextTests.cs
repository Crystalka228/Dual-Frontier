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
/// What the author of a mod reads when code of the mod threw: the type and the text of his own exception,
/// and not that of a wrapper around it.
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
