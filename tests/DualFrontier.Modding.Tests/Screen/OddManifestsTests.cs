using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.ECS;
using DualFrontier.Launcher.ModMenu;
using DualFrontier.Modding.Tests.Menu;
using DualFrontier.Modding.Tests.Pipeline;
using DualFrontier.Runtime.Input;
using DualFrontier.Tests.Shared;
using Xunit;

namespace DualFrontier.Modding.Tests.Screen;

/// <summary>
/// The menu runs in the main loop, so what a stranger has written into a manifest or thrown out of his mod must
/// not throw out of it. Every manifest here goes through the discovery of the game.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class OddManifestsTests : IDisposable
{
    private const string Odd = "tests.odd";
    private static readonly string Long = new('W', 100_000);

    private readonly TempDirectory _folder = new();

    public void Dispose() => _folder.Dispose();

    /// <summary>The field, and values that cannot be read. The text is JSON.</summary>
    public static TheoryData<string, string> Unreadable { get; } = new()
    {
        { "manifestVersion", "3" }, { "manifestVersion", "\"2\"" }, { "manifestVersion", "null" },
        { "id", "\"NoId\"" }, { "id", "\"\"" }, { "id", "7" }, { "id", "null" },
        { "name", "\"\"" }, { "name", "null" }, { "name", "[]" }, { "name", "\"\\ud800\"" },
        { "version", "\"\"" }, { "version", "\"abc\"" }, { "version", "\"1.0\"" }, { "version", "\"^1.0.0\"" },
        { "version", "\"1.0.0-beta\"" }, { "version", "\"99999999999.0.0\"" }, { "version", "1.0" },
        { "author", "{}" }, { "author", "1" },
        { "kind", "\"other\"" }, { "kind", "1" },
        { "apiVersion", "\"\"" }, { "apiVersion", "\"~2.0.0\"" }, { "apiVersion", "\"2\"" }, { "apiVersion", "2" },
        { "requiresContractsVersion", "\"\"" }, { "requiresContractsVersion", "\"abc\"" }, { "requiresContractsVersion", "\"~2.0.0\"" },
        { "requiresContractsVersion", "\"2.0\"" }, { "requiresContractsVersion", "\"^^2.0.0\"" }, { "requiresContractsVersion", "2" },
        { "hotReload", "\"yes\"" }, { "hotReload", "1" },
        { "entryAssembly", "1" }, { "entryType", "[]" },
        { "replaces", "\"A.System\"" }, { "replaces", "[1]" }, { "replaces", "[\"\"]" }, { "replaces", "[null]" },
        { "dependencies", "{}" }, { "dependencies", "[1]" }, { "dependencies", "[\"NoId\"]" }, { "dependencies", "[\"tests.a\", {}]" },
        { "dependencies", "[{}]" }, { "dependencies", "[{\"id\": null}]" }, { "dependencies", "[{\"id\": \"tests.a\", \"version\": \"abc\"}]" },
        { "dependencies", "[{\"id\": \"tests.a\", \"version\": 1}]" }, { "dependencies", "[{\"id\": \"tests.a\", \"optional\": \"no\"}]" },
        { "capabilities", "[]" }, { "capabilities", "{\"required\": \"all\"}" }, { "capabilities", "{\"required\": [\"everything\"]}" },
        { "capabilities", "{\"provided\": [1]}" }, { "capabilities", "{\"provided\": [\"\"]}" },
        { "description", "1" }, { "description", "true" }, { "description", "[\"a\"]" }, { "description", "\"\\ud800\"" },
        { "description", "{\"en\": 1}" }, { "description", "{\"en\": null}" }, { "description", "{\"no language\": \"a\"}" },
    };

    /// <summary>Values that can be read and that nobody expects.</summary>
    public static TheoryData<string, string> Readable { get; } = new()
    {
        { "name", "\"   \"" }, { "name", "\"{0} {9} {\"" }, { "name", "\"two\\nlines\\t\\u0000\\u202e\"" }, { "name", "\"\\ud83d\\ude00\\ud83d\\ude00\"" },
        { "name", "LONG" }, { "author", "\"{0} {\"" }, { "author", "LONG" }, { "author", "null" },
        { "version", "\" 1.0.0 \"" }, { "version", "\"2147483647.2147483647.2147483647\"" },
        { "requiresContractsVersion", "\"9.0.0\"" }, { "requiresContractsVersion", "\" ^2.0.0 \"" }, { "requiresContractsVersion", "null" },
        { "apiVersion", "\"9.9.9\"" }, { "apiVersion", "null" },
        { "kind", "\"SHARED\"" }, { "hotReload", "null" },
        { "entryAssembly", "\"../../elsewhere.dll\"" }, { "entryAssembly", "\"a\\u0000b\"" }, { "entryAssembly", "\"/\"" }, { "entryType", "\"Nowhere\"" },
        { "replaces", "[\"A.System\", \"A.System\"]" }, { "replaces", "[\"`[\"]" },
        { "dependencies", "[\"tests.odd\"]" }, { "dependencies", "[{\"id\": \"tests.odd\", \"version\": \"^9.0.0\"}]" },
        { "dependencies", "[\"tests.a\", \"tests.a\"]" }, { "dependencies", "[{\"id\": \"tests.a\", \"optional\": true}]" },
        { "dependencies", "[{\"id\": \"tests.plain\"}, {\"id\": \"tests.plain\", \"version\": \"^9.0.0\"}]" }, { "dependencies", "MANY" },
        { "capabilities", "{\"required\": [\"kernel.publish:A.Event\"], \"provided\": [\"mod.other.read:A.B\"]}" },
        { "capabilities", "{\"required\": null}" }, { "unknownField", "{\"a\": [1, null]}" },
        { "description", "null" }, { "description", "\"\"" }, { "description", "\"{0} {9} {\"" }, { "description", "\"two\\nlines\\t\\u0000\\u202e\"" },
        { "description", "LONG" }, { "description", "{}" }, { "description", "{\"ru\": \"\\ud83d\\ude00\"}" }, { "description", "{\"en\": \"\"}" },
    };

    [Theory]
    [MemberData(nameof(Unreadable))]
    public void AFieldThatCannotBeRead_MakesTheManifestUnreadable_AndTheMenuSaysWhy(string field, string value)
    {
        Write(Odd, field, value);
        Write("tests.plain");

        ModDiscovery found = new DefaultModDiscoverer(_folder.Path).Discover();

        found.Mods.Should().ContainSingle().Which.Manifest.Id.Should().Be("tests.plain");
        ModDiscoveryProblem problem = found.Problems.Should().ContainSingle().Subject;
        problem.Reason.Should().NotBeNullOrWhiteSpace();
        InTheMenu(screen =>
        {
            LookAtEveryRow(screen);
            screen.GoTo(Path.Combine(_folder.Path, Odd));
            screen.Draw().Texts.Should().Contain(screen.Texts[MenuText.StateUnreadable]).And.Contain(screen.Texts[MenuText.CannotBeRead]);
        });
    }

    /// <summary>To install it anew helps only against a damaged file. A mistake in it only its author can mend.</summary>
    [Fact]
    public void TheAdvice_NamesTheAuthorToo()
    {
        Write(Odd, "version", "\"1.0\"");
        InTheMenu(screen => screen.GoTo(Path.Combine(_folder.Path, Odd)).Read().Should().Contain(
            screen.Texts.Language == Language.Russian ? "сообщите автору" : "tell its author"));
    }

    /// <summary>It names the field, so that the author finds it.</summary>
    [Theory]
    [InlineData("version", "abc")]
    [InlineData("requiresContractsVersion", "abc")]
    [InlineData("apiVersion", "abc")]
    public void TheReason_NamesTheField(string field, string value)
    {
        Write(Odd, field, $"\"{value}\"");

        new DefaultModDiscoverer(_folder.Path).Discover().Problems.Should().ContainSingle()
            .Which.Reason.Should().Contain($"'{field}'").And.Contain($"'{value}'");
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{")]
    [InlineData("{}")]
    [InlineData("\u0000\u0001")]
    public void AFileThatIsNoManifest_IsAProblemAndNoMore(string text)
    {
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(_folder.File(Odd)).FullName, TestManifest.FileName), text);

        new DefaultModDiscoverer(_folder.Path).Discover().Problems.Should().ContainSingle();
        InTheMenu(LookAtEveryRow);
    }

    [Theory]
    [MemberData(nameof(Readable))]
    public void WhateverAManifestSays_TheMenuShowsItAndTriesIt(string field, string value)
    {
        Write(Odd, field, value);
        Write("tests.plain");
        Write("tests.needing", "dependencies", "[{\"id\": \"tests.odd\", \"version\": \"^1.0.0\"}]");

        new DefaultModDiscoverer(_folder.Path).Discover().Problems.Should().BeEmpty();
        InTheMenu(screen =>
        {
            LookAtEveryRow(screen);
            foreach (string modId in new[] { Odd, "tests.needing", Odd })
            {
                screen.GoTo(modId).Press(Key.Space).Draw();
                screen.Press(Key.Enter).Frame().Draw();
            }
            screen.GoTo("tests.needing").Press(Key.Space);

            // There is no assembly, so whatever is offered is refused at the end.
            screen.Press(Key.Enter).FinishCommit().Draw();
            if (screen.Screen.IsOpen)
                LookAtEveryRow(screen);
        });
    }

    /// <summary>No discovery stands before a manifest that code has made, such as that of a test.</summary>
    [Fact]
    public void AManifestThatCodeHasMade_IsShownAsItIs()
    {
        MenuHarness mods = Scenes.Game();
        mods.PutManifest(new ModManifest { Id = Odd, Name = null!, Author = null!, Version = "none", RequiresContractsVersion = "none" });
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(mods));

        LookAtEveryRow(screen);

        screen.GoTo(Odd).Picture.Details!.Facts.Should().Contain(new DetailsFact(screen.Texts[MenuText.ForEngine], "none"));
    }

    public static TheoryData<string?, string?, string, string> Faults { get; } = new()
    {
        { null, null, "", "" }, { "", "", "", "" }, { "A.B`1[[C, D]]", "`", "`", "`" }, { "+.", ".", "+", "." },
        { "{0} {", "{1}", "{2}", "{0} {" }, { Odd + " (outside its systems)", null, "X", "\r\n\t\u0000" },
        { Long, Long, Long, Long }, { "S", null, "\ud800", "\ud83d\ude00 \u202e" },
    };

    [Theory]
    [MemberData(nameof(Faults))]
    public void WhateverAFaultSays_TheMarkAndTheMenuShowIt(string? system, string? eventType, string kind, string text)
    {
        foreach (ModActivity activity in Enum.GetValues<ModActivity>())
        {
            foreach (string modId in new[] { Scenes.Broken, "tests.nobody" })
            {
                foreach (Language language in ScreenHarness.Languages)
                {
                    MenuHarness mods = Scenes.Game();
                    mods.Engine.Faults.ReportFault(new ModFaultReport(modId, system, activity, eventType, kind, text));
                    using var screen = new ScreenHarness(mods, language);
                    if (screen.Frame().Screen.View is not null)
                        screen.Draw();
                    LookAtEveryRow(Scenes.Open(screen));
                    screen.Press(Key.Enter).FinishCommit();
                    if (screen.Screen.View is not null)
                        screen.Draw();
                }
            }
        }
    }

    private static void LookAtEveryRow(ScreenHarness screen)
    {
        int rows = screen.Picture.List.Items.Count;
        screen.Press(Key.Home).Draw();
        for (int i = 1; i < rows; i++)
            screen.Press(Key.Down).Draw();
        screen.Picture.Selected.Should().Be(rows - 1);
    }

    private void InTheMenu(Action<ScreenHarness> look)
    {
        foreach (Language language in ScreenHarness.Languages)
        {
            using ScreenHarness screen = Scenes.Open(new ScreenHarness(new MenuHarness { Folder = _folder.Path }, language));
            look(screen);
        }
    }

    // The value is put in as text, because a tree of JSON holds none that cannot be written.
    private void Write(string folder, string? field = null, string? value = null)
    {
        var fields = new Dictionary<string, string>
        {
            ["manifestVersion"] = "\"3\"", ["id"] = $"\"{folder}\"", ["name"] = $"\"{folder}\"", ["version"] = "\"1.0.0\"",
            ["hotReload"] = "true",
        };
        if (field is not null)
        {
            fields[field] = value! switch
            {
                "LONG" => $"\"{Long}\"",
                "MANY" => $"[{string.Join(", ", Enumerable.Range(0, 2000).Select(i => $"\"tests.absent{i}\""))}]",
                _ => value!,
            };
        }
        File.WriteAllText(
            Path.Combine(Directory.CreateDirectory(_folder.File(folder)).FullName, TestManifest.FileName),
            $"{{ {string.Join(", ", fields.Select(entry => $"\"{entry.Key}\": {entry.Value}"))} }}", new UTF8Encoding(false));
    }
}
