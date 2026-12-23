using System;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Interop;
using Xunit;

namespace DualFrontier.Modding.Tests.Api;

/// <summary>
/// Whose field it is, and so which capability opens it, is what the registry remembers of the
/// registration (FIELDS section 8, IModApi wiring). The mod ids here have more than one part, and one of
/// them is the beginning of another, so that no rule over the text of a field id can pass.
/// </summary>
public sealed class FieldOwnerTests : IDisposable
{
    private const string Climate = "tests.climate";
    private const string ClimateData = "tests.climate.data";
    private const string Reader = "tests.reader";
    private const string Field = "tests.climate.data.heat";

    private readonly NativeWorld _world = new();

    public void Dispose() => _world.Dispose();

    [Fact]
    public void AForeignField_OpensWithTheTokenOfItsOwner()
    {
        IFieldHandle registered = RegisterAs(ClimateData);

        Api(Reader, Read(ClimateData)).GetField<float>(Field).Should().BeSameAs(registered);
    }

    [Theory]
    [InlineData("tests")]
    [InlineData(Climate)]
    [InlineData(Reader)]
    public void AForeignField_StaysShut_ForTheTokenOfAnotherName(string named)
    {
        RegisterAs(ClimateData);

        Action get = () => Api(Reader, Read(named)).GetField<float>(Field);

        get.Should().Throw<CapabilityViolationException>().WithMessage($"*'{Read(ClimateData)}'*");
    }

    /// <summary>The id begins with the id of the caller, and still another mod registered it.</summary>
    [Fact]
    public void AModWhoseIdBeginsTheFieldId_IsNotItsOwner()
    {
        RegisterAs(ClimateData);

        Action get = () => Api(Climate, Read(Climate)).GetField<float>(Field);

        get.Should().Throw<CapabilityViolationException>().WithMessage($"*'{Read(ClimateData)}'*");
        Action register = () => Api(Climate, Write(Climate)).RegisterField<float>(Field, 2, 2);
        register.Should().Throw<InvalidOperationException>().WithMessage($"*mod.{ClimateData}*");
    }

    [Fact]
    public void AnOwnField_NeedsTheOwnToken()
    {
        RegisterFieldAs(Climate, Field);

        Api(Climate, Read(Climate)).GetField<float>(Field).Id.Should().Be(Field);
        Action without = () => Api(Climate).GetField<float>(Field);
        without.Should().Throw<CapabilityViolationException>();
    }

    [Fact]
    public void AFieldOfNobody_IsOutOfReachForAMod_AndAnUnknownOneIsNotRegistered()
    {
        _world.Fields.Register<float>(Field, 2, 2);

        Action nobodys = () => Api(Reader, Read(ClimateData)).GetField<float>(Field);
        Action unknown = () => Api(Reader, Read(ClimateData)).GetField<float>("tests.climate.data.cold");

        nobodys.Should().Throw<CapabilityViolationException>().WithMessage("*belongs to no mod*");
        unknown.Should().Throw<InvalidOperationException>().WithMessage("*not registered*");
    }

    private static string Read(string modId) => $"mod.{modId}.field.read:{Field}";

    private static string Write(string modId) => $"mod.{modId}.field.write:{Field}";

    private IFieldHandle RegisterAs(string modId) => RegisterFieldAs(modId, Field);

    private IFieldHandle RegisterFieldAs(string modId, string field)
        => Api(modId, $"mod.{modId}.field.write:{field}").RegisterField<float>(field, 2, 2);

    /// <summary>
    /// The tokens go through the grammar, so a misspelt one fails here. The grammar is all they pass: a mod
    /// whose manifest requires a token of its own field is refused at the load, because no dependency provides
    /// it (MOD_OS_ARCHITECTURE section 3.5, static check at load time).
    /// </summary>
    private RestrictedFieldApi Api(string modId, params string[] tokens)
        => new(_world.Fields, modId, ManifestCapabilities.Parse(tokens, null).Required);
}
