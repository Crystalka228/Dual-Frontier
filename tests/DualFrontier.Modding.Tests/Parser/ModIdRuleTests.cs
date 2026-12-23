using System;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using Xunit;

namespace DualFrontier.Modding.Tests.Parser;

/// <summary>
/// The id of a mod and the id in a dependency go by one rule. If the first were looser, a mod could be
/// loaded that no other mod can depend on.
/// </summary>
public sealed class ModIdRuleTests
{
    private const string Rule = "small letters, digits and dots, with at least one dot and no empty part";

    [Theory]
    [InlineData("nodots")]
    [InlineData("com.Example.mod")]
    [InlineData("com.example.my-mod")]
    [InlineData("com.example.my_mod")]
    [InlineData("com..mod")]
    [InlineData(".com.mod")]
    [InlineData("com.mod.")]
    [InlineData("com.example mod")]
    [InlineData(" com.mod")]
    [InlineData("com.mod\\n")]
    [InlineData("com.m\\u00f6d")]
    public void AnIdThatBreaksTheRule_IsRefusedInEveryPlace(string idInJson)
    {
        string own = Manifest(idInJson, "");
        string asText = Manifest("com.example.x", $$""", "dependencies": ["{{idInJson}}"]""");
        string asObject = Manifest("com.example.x", $$""", "dependencies": [{ "id": "{{idInJson}}" }]""");

        foreach (string json in new[] { own, asText, asObject })
        {
            Action parse = () => ManifestParser.Parse(json, "here/mod.manifest.json");
            parse.Should().Throw<InvalidOperationException>()
                .WithMessage("*here/mod.manifest.json*").WithMessage($"*{Rule}*");
        }

        string id = System.Text.Json.JsonDocument.Parse($"\"{idInJson}\"").RootElement.GetString()!;
        Action construct = () => ModDependency.Required(id);
        construct.Should().Throw<ArgumentException>().WithMessage($"*{Rule}*");
    }

    [Theory]
    [InlineData("a.b")]
    [InlineData("com.example.voidmagic")]
    [InlineData("4x.2.mods")]
    public void AnIdThatKeepsTheRule_IsAcceptedInEveryPlace(string id)
    {
        ModManifest manifest = ManifestParser.Parse(Manifest(id, $$""", "dependencies": ["{{id}}"]"""));

        manifest.Id.Should().Be(id);
        manifest.Dependencies.Should().Equal(ModDependency.Required(id));
    }

    private static string Manifest(string id, string more)
        => $$"""{ "manifestVersion": "3", "id": "{{id}}", "name": "Test", "version": "1.0.0"{{more}} }""";
}
