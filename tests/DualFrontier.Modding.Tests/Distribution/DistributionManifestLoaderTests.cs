using System;
using System.IO;
using DualFrontier.Application.Distribution;
using DualFrontier.Contracts.Distribution;
using DualFrontier.Core.Interop;
using DualFrontier.Modding.Tests.Pipeline;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Distribution;

/// <summary>
/// The distribution manifest and its strict loader. A refusal is a start that the folder of the game does not
/// allow, and it names the file and the field, because the parser of a mod manifest would pass over the same
/// slip.
/// </summary>
public sealed class DistributionManifestLoaderTests
{
    private const string Valid = """
    {
      "manifestVersion": "1",
      "product": { "id": "test.product", "name": "Test", "version": "1.2.3" },
      "rootMods": ["mod.a", "mod.b"],
      "scenario": {
        "id": "default",
        "worldSeed": 7,
        "mapWidth": 200,
        "mapHeight": 200,
        "obstacleCount": 800,
        "obstacleSeed": 42,
        "factorySeed": 42,
        "itemFactorySeed": 43,
        "counts": { "pawns": 50, "food": 150, "water": 50, "beds": 30, "decorations": 25 }
      },
      "assetRoots": ["assets"],
      "saveNamespace": "test.save",
      "minEngineCapabilities": []
    }
    """;

    [Fact]
    public void AWellFormedManifestParsesEveryField()
    {
        DistributionManifest m = DistributionManifestLoader.Parse(Valid, "test.json");

        m.ManifestVersion.Should().Be("1");
        m.Product.Id.Should().Be("test.product");
        m.Product.Name.Should().Be("Test");
        m.Product.Version.Should().Be("1.2.3");
        m.RootMods.Should().Equal("mod.a", "mod.b");
        m.AssetRoots.Should().Equal("assets");
        m.SaveNamespace.Should().Be("test.save");
        m.MinEngineCapabilities.Should().BeEmpty();

        ScenarioConfig s = m.Scenario;
        s.Id.Should().Be("default");
        s.WorldSeed.Should().Be(7);
        s.MapWidth.Should().Be(200);
        s.MapHeight.Should().Be(200);
        s.ObstacleCount.Should().Be(800);
        s.ObstacleSeed.Should().Be(42);
        s.FactorySeed.Should().Be(42);
        s.ItemFactorySeed.Should().Be(43);
        s.Counts.Pawns.Should().Be(50);
        s.Counts.Food.Should().Be(150);
        s.Counts.Water.Should().Be(50);
        s.Counts.Beds.Should().Be(30);
        s.Counts.Decorations.Should().Be(25);
    }

    [Fact]
    public void RootModOrderIsPreserved()
    {
        DistributionManifest m = DistributionManifestLoader.Parse(Valid, "test.json");

        m.RootMods.Should().Equal(
            new[] { "mod.a", "mod.b" },
            "the discoverer has no ordering semantics of its own — it returns filesystem order — " +
            "so the manifest's order is the only declared one and must survive the read");
    }

    [Fact]
    public void AnUnknownTopLevelKeyIsRefusedAndNamed()
    {
        string withStray = Valid.Replace("\"saveNamespace\"", "\"saveNamesapce\"");

        Action act = () => DistributionManifestLoader.Parse(withStray, "test.json");

        act.Should().Throw<CannotStartException>()
            .WithMessage("*unknown key*saveNamesapce*",
                "a complaint about the missing saveNamespace would point at the wrong end of the slip");
    }

    [Fact]
    public void AnUnknownNestedKeyIsRefusedWithItsPath()
    {
        string withStray = Valid.Replace("\"pawns\": 50", "\"pawns\": 50, \"colonists\": 50");

        Action act = () => DistributionManifestLoader.Parse(withStray, "test.json");

        act.Should().Throw<CannotStartException>()
            .WithMessage("*scenario.counts.colonists*",
                "the path matters: 'unknown key colonists' would leave the author hunting for " +
                "which of four objects it was in");
    }

    [Fact]
    public void KeysAreCaseSensitive()
    {
        string wrongCase = Valid.Replace("\"rootMods\"", "\"RootMods\"");

        Action act = () => DistributionManifestLoader.Parse(wrongCase, "test.json");

        act.Should().Throw<CannotStartException>()
            .WithMessage("*RootMods*");
    }

    [Theory]
    [InlineData("manifestVersion")]
    [InlineData("product")]
    [InlineData("rootMods")]
    [InlineData("scenario")]
    [InlineData("assetRoots")]
    [InlineData("saveNamespace")]
    [InlineData("minEngineCapabilities")]
    public void EveryTopLevelFieldIsRequired(string field)
    {
        string without = RemoveKey(Valid, field);

        Action act = () => DistributionManifestLoader.Parse(without, "test.json");

        act.Should().Throw<CannotStartException>()
            .WithMessage($"*{field}*", "no field has a default");
    }

    [Fact]
    public void AWrongManifestVersionIsRefusedWithBothVersionsNamed()
    {
        string v2 = Valid.Replace("\"manifestVersion\": \"1\"", "\"manifestVersion\": \"2\"");

        Action act = () => DistributionManifestLoader.Parse(v2, "test.json");

        act.Should().Throw<CannotStartException>()
            .WithMessage("*'2'*")
            .WithMessage("*'1'*", "the reader must be told what it got AND what this build accepts");
    }

    [Fact]
    public void AFieldOfTheWrongTypeIsRefused()
    {
        string stringSeed = Valid.Replace("\"worldSeed\": 7", "\"worldSeed\": \"7\"");

        Action act = () => DistributionManifestLoader.Parse(stringSeed, "test.json");

        act.Should().Throw<CannotStartException>()
            .WithMessage("*worldSeed*integer*");
    }

    [Fact]
    public void MalformedJsonIsRefusedWithTheSourcePathNamed()
    {
        Action act = () => DistributionManifestLoader.Parse("{ not json", "somewhere/game.manifest.json");

        act.Should().Throw<CannotStartException>()
            .WithMessage("*somewhere/game.manifest.json*",
                "one loader may serve several distributions; the failure must say which file");
    }

    [Fact]
    public void TheShippedManifestIsValidAndDescribesTheVanillaColony()
    {
        string path = DistributionManifestLoader.Locate();
        DistributionManifest m = DistributionManifestLoader.Load(path);

        m.Product.Id.Should().Be("dualfrontier.vanilla");
        m.Scenario.Counts.Pawns.Should().Be(50, "the integration suite asserts on a colony of that size");
        m.Scenario.MapWidth.Should().Be(200);
        m.Scenario.MapHeight.Should().Be(200);
        m.RootMods.Should().Contain("dualfrontier.vanilla.core");
    }

    [Fact]
    public void AnExplicitPathThatDoesNotExistFailsNamingThePath()
    {
        string absent = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "game.manifest.json");

        Action act = () => DistributionManifestLoader.Load(absent);

        act.Should().Throw<CannotStartException>().WithMessage($"*{absent}*cannot be read*");
    }

    [Fact]
    public void AMissingManifestIsAnsweredWithEveryPlaceThatWasLookedAt()
    {
        using var folder = new TemporaryMods("game");
        string program = Directory.CreateDirectory(Path.Combine(folder.Root, "bin")).FullName;

        Action act = () => DistributionManifestLoader.Locate(program);

        act.Should().Throw<CannotStartException>()
            .WithMessage("the game is incomplete: game.manifest.json is missing*")
            .WithMessage($"*{Path.Combine(program, "game.manifest.json")}, " +
                         $"{Path.Combine(folder.Root, "game.manifest.json")}, *")
            .WithMessage("*; unpack the game again");
    }

    [Fact]
    public void AManifestThatCannotBeReadIsRefusedAndNotThrownAsItCame()
    {
        // A directory under the name of the file is refused to every user, also to root.
        using var folder = new TemporaryMods("game.manifest.json");

        Action act = () => DistributionManifestLoader.Load(folder.Root);

        act.Should().Throw<CannotStartException>().WithMessage($"*{folder.Root}*cannot be read*");
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void AnEmptyAssetRootIsRefused(string root)
    {
        string json = Valid.Replace("\"assetRoots\": [\"assets\"]", $"\"assetRoots\": [\"{root}\"]");

        Action act = () => DistributionManifestLoader.Parse(json, "test.json");

        act.Should().Throw<CannotStartException>().WithMessage("*empty path*assetRoots*");
    }

    [Theory]
    [InlineData("\"pawns\": 50", "\"pawns\": -1", "scenario.counts.pawns")]
    [InlineData("\"food\": 150", "\"food\": -7", "scenario.counts.food")]
    [InlineData("\"water\": 50", "\"water\": -1", "scenario.counts.water")]
    [InlineData("\"beds\": 30", "\"beds\": -1", "scenario.counts.beds")]
    [InlineData("\"decorations\": 25", "\"decorations\": -1", "scenario.counts.decorations")]
    [InlineData("\"obstacleCount\": 800", "\"obstacleCount\": -800", "scenario.obstacleCount")]
    public void ANegativeCountIsRefusedByName(string from, string to, string field)
    {
        Action act = () => DistributionManifestLoader.Parse(Valid.Replace(from, to), "test.json");

        act.Should().Throw<CannotStartException>()
            .WithMessage($"*{field}*")
            .WithMessage("*cannot be negative*");
    }

    [Theory]
    [InlineData("\"mapWidth\": 200", "\"mapWidth\": 0", "scenario.mapWidth")]
    [InlineData("\"mapHeight\": 200", "\"mapHeight\": -200", "scenario.mapHeight")]
    public void AMapWithNoAreaIsRefusedByName(string from, string to, string field)
    {
        Action act = () => DistributionManifestLoader.Parse(Valid.Replace(from, to), "test.json");

        act.Should().Throw<CannotStartException>()
            .WithMessage($"*{field}*")
            .WithMessage("*at least one tile*");
    }

    [Fact]
    public void ZeroCountsAreLegal()
    {
        // A scenario may ask for an empty colony.
        string json = Valid.Replace(
            "\"counts\": { \"pawns\": 50, \"food\": 150, \"water\": 50, \"beds\": 30, \"decorations\": 25 }",
            "\"counts\": { \"pawns\": 0, \"food\": 0, \"water\": 0, \"beds\": 0, \"decorations\": 0 }");

        DistributionManifest m = DistributionManifestLoader.Parse(json, "test.json");

        m.Scenario.Counts.Should().Be(new ScenarioCounts(0, 0, 0, 0, 0));
    }

    [Fact]
    public void ANegativeSeedIsLegal()
    {
        string json = Valid.Replace("\"worldSeed\": 7", "\"worldSeed\": -7")
                           .Replace("\"factorySeed\": 42", "\"factorySeed\": -42");

        DistributionManifest m = DistributionManifestLoader.Parse(json, "test.json");

        m.Scenario.WorldSeed.Should().Be(-7);
        m.Scenario.FactorySeed.Should().Be(-42);
    }

    [Theory]
    [InlineData("[]", 0)]
    [InlineData("[\"assets\", \"dlc-assets\"]", 2)]
    public void AnAssetRootCountTheEngineCannotHonourIsRefused(string roots, int count)
    {
        // The Launcher takes the first root without a bounds check.
        string json = Valid.Replace("\"assetRoots\": [\"assets\"]", $"\"assetRoots\": {roots}");

        Action act = () => DistributionManifestLoader.Parse(json, "test.json");

        act.Should().Throw<CannotStartException>()
            .WithMessage($"*declares {count} assetRoots*exactly one*");
    }

    private static string RemoveKey(string json, string key)
    {
        int start = json.IndexOf($"\"{key}\"", StringComparison.Ordinal);
        start.Should().BeGreaterThan(-1, $"the fixture must contain '{key}'");

        // Walk to the end of this member: past its value, stopping at the comma or the closing
        // brace that ends it at THIS nesting depth.
        int i = json.IndexOf(':', start) + 1;
        int depth = 0;
        while (i < json.Length)
        {
            char c = json[i];
            if (c is '{' or '[') depth++;
            else if (c is '}' or ']')
            {
                if (depth == 0) break;
                depth--;
            }
            else if (c == ',' && depth == 0) { i++; break; }
            i++;
        }
        return json.Remove(start, i - start);
    }
}
