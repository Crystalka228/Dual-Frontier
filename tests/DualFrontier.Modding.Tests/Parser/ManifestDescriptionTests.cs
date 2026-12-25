using System;
using System.Collections.Generic;
using System.IO;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Modding.Tests.Pipeline;
using Xunit;

namespace DualFrontier.Modding.Tests.Parser;

/// <summary>The field <c>description</c> of a mod manifest (MOD_OS_ARCHITECTURE section 2.2).</summary>
public sealed class ManifestDescriptionTests
{
    private static string Manifest(string? description)
        => "{ \"manifestVersion\": \"3\", \"id\": \"tests.description\", \"name\": \"Test\", \"version\": \"1.0.0\"" +
           (description is null ? " }" : $", \"description\": {description} }}");

    private static ModDescription Read(string? description)
        => ManifestParser.Parse(Manifest(description)).Description;

    [Theory]
    [InlineData(null)]
    [InlineData("null")]
    [InlineData("\"\"")]
    [InlineData("\"  \\t\\n \"")]
    [InlineData("{}")]
    [InlineData("{ \"en\": \"\", \"ru\": \" \\t\" }")]
    public void WithoutTheField_ThereIsNone(string? description)
    {
        ModDescription read = Read(description);

        read.Should().BeSameAs(ModDescription.None);
        read.IsEmpty.Should().BeTrue();
        read.In("en").Should().BeNull();
        new ModManifest().Description.Should().BeSameAs(ModDescription.None);
    }

    [Fact]
    public void OneText_IsForEveryLanguage()
    {
        ModDescription read = Read("\"Does a thing.\"");

        read.IsEmpty.Should().BeFalse();
        read.ForAll.Should().Be("Does a thing.");
        read.ByLanguage.Should().BeEmpty();
        read.In("en").Should().Be("Does a thing.");
        read.In("ru").Should().Be("Does a thing.");
    }

    [Fact]
    public void AnObject_GivesATextForEachLanguage()
    {
        ModDescription read = Read("""{ "en": "A thing.", "ru": "Вещь.", "pt-BR": "Coisa.", "en": "Second." }""");

        read.ForAll.Should().BeNull();
        read.ByLanguage.Keys.Should().BeEquivalentTo("en", "ru", "pt-BR");
        read.In("en").Should().Be("A thing.", "a language written twice counts the first time");
        read.In("ru").Should().Be("Вещь.");
        read.In("PT-br").Should().Be("Coisa.");
    }

    /// <summary>A text left empty for a language is none, so the reader gets the one of another language.</summary>
    [Theory]
    [InlineData("""{ "en": "  ", "ru": "text" }""")]
    [InlineData("""{ "en": "", "ru": "text", "de": "\n" }""")]
    public void ABlankMember_IsPassedOver(string description)
    {
        ModDescription read = Read(description);

        read.ByLanguage.Keys.Should().Equal("ru");
        read.In("en").Should().Be("text");
    }

    [Fact]
    public void TheFieldName_IsReadWithoutRegardToCase()
        => ManifestParser.Parse(Manifest(null).Replace(" }", ", \"Description\": \"x\" }")).Description.ForAll
            .Should().Be("x");

    [Fact]
    public void TheLanguageAskedFor_ThenTheOneText_ThenEnglish_ThenTheFirst()
    {
        var all = new ModDescription
        {
            ForAll = "one",
            ByLanguage = new Dictionary<string, string> { ["en"] = "english", ["ru"] = "russian" },
        };
        all.In("ru").Should().Be("russian");
        all.In("de").Should().Be("one");

        Read("""{ "ru": "russian", "en": "english", "de": "german" }""").In("fr").Should().Be("english");
        Read("""{ "ru": "russian", "de": "german", "pl": "polish" }""").In("fr").Should().Be("german");
    }

    [Theory]
    [InlineData("7")]
    [InlineData("true")]
    [InlineData("false")]
    [InlineData("[]")]
    [InlineData("[\"text\"]")]
    public void ANumber_MakesTheManifestUnreadable(string description)
    {
        Action parse = () => ManifestParser.Parse(Manifest(description), "mods/x/mod.manifest.json");

        parse.Should().Throw<InvalidOperationException>()
            .WithMessage("Mod manifest field 'description' at 'mods/x/mod.manifest.json' must be*");
    }

    [Theory]
    [InlineData("""{ "en": 1 }""")]
    [InlineData("""{ "en": null }""")]
    [InlineData("""{ "en": "a", "ru": [] }""")]
    [InlineData("""{ "en": {} }""")]
    [InlineData("""{ "en": "a", "en": 2 }""")]
    public void AMemberThatIsNoText_MakesTheManifestUnreadable(string description)
    {
        Action parse = () => ManifestParser.Parse(Manifest(description), "mods/x/mod.manifest.json");

        parse.Should().Throw<InvalidOperationException>().WithMessage("*'description'*'mods/x/mod.manifest.json'*");
    }

    [Theory]
    [InlineData("")]
    [InlineData("e")]
    [InlineData("engl")]
    [InlineData("EN")]
    [InlineData("en_US")]
    [InlineData("en-")]
    [InlineData("en-U")]
    [InlineData("en-abcdefghi")]
    [InlineData("en\\n")]
    [InlineData("ру")]
    public void ANameThatIsNoLanguage_MakesTheManifestUnreadable(string language)
    {
        Action parse = () => ManifestParser.Parse(Manifest($"{{ \"{language}\": \"text\" }}"), "mods/x/mod.manifest.json");

        parse.Should().Throw<InvalidOperationException>().WithMessage("*'description'*'mods/x/mod.manifest.json'*");
    }

    [Theory]
    [InlineData("de")]
    [InlineData("fil")]
    [InlineData("zh-Hans")]
    [InlineData("zh-Hans-CN")]
    [InlineData("es-419")]
    public void AName_ThatIsALanguage_IsRead(string language)
        => Read($"{{ \"{language}\": \"text\" }}").In(language).Should().Be("text");

    [Fact]
    public void EveryShippedManifest_SaysWhatTheModDoes_InBothLanguages()
    {
        string[] manifests = Directory.GetFiles(
            Path.Combine(Repository.Root, "mods"), TestManifest.FileName, SearchOption.AllDirectories);
        int shipped = 0;
        foreach (string path in manifests)
        {
            if (IsBuildOutput(path))
                continue;

            shipped++;
            ModDescription description = ManifestParser.Parse(File.ReadAllText(path), path).Description;
            description.ForAll.Should().BeNull(path);
            description.ByLanguage.Keys.Should().BeEquivalentTo(["en", "ru"], path);
            description.In("en").Should().MatchRegex("^[ -~]+$", path);
            description.In("ru").Should().MatchRegex("[а-яё]", path);
        }

        shipped.Should().Be(10);
    }

    /// <summary>A manifest that the game could read stays readable, whatever the reader learns.</summary>
    [Fact]
    public void EveryManifestOfTheTree_StillParses()
    {
        int read = 0;
        foreach (string folder in new[] { "mods", "tests" })
        {
            foreach (string path in Directory.GetFiles(
                Path.Combine(Repository.Root, folder), TestManifest.FileName, SearchOption.AllDirectories))
            {
                if (IsBuildOutput(path))
                    continue;

                read++;
                Action parse = () => ManifestParser.Parse(File.ReadAllText(path), path);
                parse.Should().NotThrow(path);
            }
        }

        read.Should().BeGreaterThan(10);
    }

    private static bool IsBuildOutput(string path)
    {
        string relative = Path.GetRelativePath(Repository.Root, path).Replace('\\', '/');
        return relative.Contains("/bin/", StringComparison.Ordinal) || relative.Contains("/obj/", StringComparison.Ordinal);
    }
}
