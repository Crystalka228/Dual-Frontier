using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using DualFrontier.Application.Settings;
using DualFrontier.Core.Diagnostics;
using Xunit;

namespace DualFrontier.Modding.Tests.Settings;

/// <summary>
/// The settings file: what is read from it, what survives a write, and what a broken or a newer one costs. Every
/// store here has a folder of its test.
/// </summary>
public sealed class SettingsStoreTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly EngineLog _log = new(() => TextWriter.Null, () => TextWriter.Null);

    private string Folder => _temp.File("game");

    private string FilePath => Path.Combine(Folder, "settings.json");

    private string BrokenPath => Path.Combine(Folder, "settings.broken.json");

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void NoFile_IsTheDefaults_AndNothingIsWritten()
    {
        SettingsStore store = Open();

        Same(store.Current, new PlayerSettings());
        store.Current.Transitions.Should().BeTrue();
        store.Current.LiveBackground.Should().BeTrue();
        store.ReadProblems.Should().BeEmpty();
        store.TrySave(store.Current with { Transitions = true }, out string? failure).Should().BeTrue();
        failure.Should().BeNull();
        Directory.Exists(Folder).Should().BeFalse("starting the game makes no file and no folder");

        store.TrySave(store.Current with { Transitions = false }, out _).Should().BeTrue();

        Document()["settingsVersion"]!.GetValue<int>().Should().Be(1);
        Document()["transitions"]!.GetValue<bool>().Should().BeFalse();
        Directory.GetFiles(Folder).Should().Equal(FilePath);
        Warnings().Should().Be(0);
    }

    [Fact]
    public void WhatIsSaved_IsReadByTheNextStart()
    {
        var off = new ModOffRecord("fault", "\u0421\u043B\u043E\u043C: <x> \"y\"", "0.1.0", 2000, "2026-01-02T03:04:05Z");
        PlayerSettings chosen = new()
        {
            Language = "ru",
            Transitions = false,
            LiveBackground = false,
            ChosenMods = ["some.weather", "some.other"],
            ModsOff = new Dictionary<string, ModOffRecord> { ["some.weather"] = off },
        };

        Open().TrySave(chosen, out _).Should().BeTrue();

        Same(Open().Current, chosen);
        File.ReadAllText(FilePath).Should().Contain("\u0421\u043B\u043E\u043C", "a person reads this file");
    }

    [Fact]
    public void ALanguageThatIsTakenBack_LeavesTheFile()
    {
        SettingsStore store = Open();
        store.TrySave(store.Current with { Language = "en" }, out _);

        store.TrySave(store.Current with { Language = null }, out _);

        Document().AsObject().ContainsKey("language").Should().BeFalse();
        Open().Current.Language.Should().BeNull();
    }

    [Fact]
    public void AnUnknownKey_IsWrittenBack()
    {
        Write("""
            {
              // a comment and a trailing comma are allowed
              "settingsVersion": 1,
              "theme": { "name": "dark", "list": [1, 2] },
              "Language": "kept, the case counts",
              "mods": {
                "favourites": ["x"],
                "off": { "some.weather": { "kind": "fault", "note": "mine" }, },
              },
            }
            """);
        SettingsStore store = Open();
        store.ReadProblems.Should().BeEmpty();

        store.TrySave(
            store.Current with
            {
                Language = "en",
                ChosenMods = ["some.weather"],
                ModsOff = new Dictionary<string, ModOffRecord>
                {
                    ["some.weather"] = new("refused", "no room", "2", 0, "now"),
                },
            },
            out _).Should().BeTrue();

        JsonNode written = Document();
        written["theme"]!["name"]!.GetValue<string>().Should().Be("dark");
        written["theme"]!["list"]!.AsArray().Count.Should().Be(2);
        written["Language"]!.GetValue<string>().Should().Be("kept, the case counts");
        written["language"]!.GetValue<string>().Should().Be("en");
        written["mods"]!["favourites"]!.AsArray().Count.Should().Be(1);
        written["mods"]!["off"]!["some.weather"]!["note"]!.GetValue<string>().Should().Be("mine");
        written["mods"]!["off"]!["some.weather"]!["reason"]!.GetValue<string>().Should().Be("no room");
    }

    [Fact]
    public void AWrongKind_CostsOnlyThatKey()
    {
        Write("""
            {
              "language": 5,
              "transitions": "no",
              "liveBackground": false,
              "mods": {
                "chosen": ["a.b", 7, "Not An Id", null, "a.b", "c.d"],
                "off": { "c.d": true, "e.f": { "kind": "fault", "tick": "x", "version": "3" }, "Bad": {} }
              }
            }
            """);

        SettingsStore store = Open();

        store.Current.Language.Should().BeNull();
        store.Current.Transitions.Should().BeTrue();
        store.Current.LiveBackground.Should().BeFalse("the other keys count");
        store.Current.ChosenMods.Should().Equal("a.b", "c.d");
        store.Current.ModsOff.Keys.Should().Equal("e.f");
        store.Current.ModsOff["e.f"].Should().Be(new ModOffRecord("fault", "", "3", 0, ""));
        store.ReadProblems.Should().HaveCount(8);
        Warnings().Should().Be(8);

        store.TrySave(store.Current with { LiveBackground = true }, out _).Should().BeTrue();

        Document()["language"]!.GetValue<int>().Should().Be(5, "a key that was not changed stays as it stands");
        Document()["mods"]!["chosen"]!.AsArray().Count.Should().Be(6);
        File.Exists(BrokenPath).Should().BeFalse();
    }

    [Theory]
    [InlineData("""{ "mods": 5, "transitions": false }""")]
    [InlineData("""{ "mods": { "chosen": "a.b", "off": [] }, "transitions": false }""")]
    public void ModsOfAWrongKind_AreReplacedByTheNextChoice(string json)
    {
        Write(json);
        SettingsStore store = Open();
        store.Current.Transitions.Should().BeFalse();
        store.Current.ChosenMods.Should().BeEmpty();
        store.ReadProblems.Should().NotBeEmpty();

        store.TrySave(
            store.Current with
            {
                ChosenMods = ["a.b"],
                ModsOff = new Dictionary<string, ModOffRecord> { ["a.b"] = new("fault", "r", "1", 3, "t") },
            },
            out _).Should().BeTrue();

        PlayerSettings read = Open().Current;
        read.ChosenMods.Should().Equal("a.b");
        read.ModsOff.Keys.Should().Equal("a.b");
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]
    [InlineData("[1]")]
    [InlineData("""{ "transitions": true, "transitions": false }""")]
    [InlineData("""{ "liveBackground": false, "language": "\ud800" }""")]
    // Half a character under a key the program does not know: it cannot be written back.
    [InlineData("""{ "liveBackground": false, "theme": ["\udc00"] }""")]
    public void ABrokenFile_IsMovedAside_NotLost(string broken)
    {
        Write(broken);
        File.WriteAllText(BrokenPath, "an older one");

        SettingsStore store = Open();

        Same(store.Current, new PlayerSettings());
        store.ReadProblems.Should().ContainSingle();
        Warnings().Should().Be(1);
        File.ReadAllText(FilePath).Should().Be(broken, "nothing is written until something changes");
        File.ReadAllText(BrokenPath).Should().Be("an older one");

        store.TrySave(store.Current with { Transitions = false }, out _).Should().BeTrue();

        File.ReadAllText(BrokenPath).Should().Be(broken);
        Document()["transitions"]!.GetValue<bool>().Should().BeFalse();
    }

    [Fact]
    public void ANewerVersion_KeepsItsNumber()
    {
        Write("""{ "settingsVersion": 7, "language": "en", "future": 1 }""");
        SettingsStore store = Open();
        store.Current.Language.Should().Be("en");
        store.ReadProblems.Should().BeEmpty();

        store.TrySave(store.Current with { Transitions = false }, out _).Should().BeTrue();

        Document()["settingsVersion"]!.GetValue<int>().Should().Be(7);
        Document()["future"]!.GetValue<int>().Should().Be(1);
    }

    [Theory]
    [InlineData("""{ "language": "en" }""", 0)]
    [InlineData("""{ "settingsVersion": "2", "language": "en" }""", 1)]
    [InlineData("""{ "settingsVersion": 0, "language": "en" }""", 1)]
    public void AFileWithoutAVersion_GetsOne(string json, int problems)
    {
        Write(json);
        SettingsStore store = Open();
        store.ReadProblems.Should().HaveCount(problems);

        store.TrySave(store.Current with { Transitions = false }, out _).Should().BeTrue();

        Document()["settingsVersion"]!.GetValue<int>().Should().Be(1);
    }

    [UnixFact]
    public void AWriteThatIsCutShort_LeavesTheOldFile()
    {
        SettingsStore store = Open();
        store.TrySave(store.Current with { Language = "ru" }, out _).Should().BeTrue();
        byte[] before = File.ReadAllBytes(FilePath);
        // What a process that died in the middle of a write leaves behind.
        File.WriteAllText(Path.Combine(Folder, "settings.json.1.tmp"), "{ \"langu");
        // The file that this process writes first takes no byte, like a full disk.
        string temporary = Path.Combine(Folder, $"settings.json.{Environment.ProcessId}.tmp");
        File.CreateSymbolicLink(temporary, "/dev/full");

        store.TrySave(store.Current with { Transitions = false }, out string? failure).Should().BeFalse();

        failure.Should().NotBeNullOrEmpty();
        File.ReadAllBytes(FilePath).Should().Equal(before);
        File.Exists(temporary).Should().BeFalse("what was begun is removed");
        store.Current.Transitions.Should().BeFalse("the value stays in memory");
        Warnings().Should().Be(1);
        Open().Current.Language.Should().Be("ru");

        store.TrySave(store.Current with { LiveBackground = false }, out _).Should().BeTrue();

        PlayerSettings read = Open().Current;
        read.Transitions.Should().BeFalse("the next write carries what the failed one had");
        read.LiveBackground.Should().BeFalse();
    }

    [UnixFact]
    public void TheOldFile_IsNeverWrittenInto()
    {
        SettingsStore store = Open();
        store.TrySave(store.Current with { Language = "ru" }, out _);
        string before = File.ReadAllText(FilePath);

        // A handle on the file that is there now keeps reading it when another file takes its name.
        using var held = new StreamReader(
            new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        store.TrySave(store.Current with { Language = "en" }, out _).Should().BeTrue();

        held.ReadToEnd().Should().Be(before);
        File.ReadAllText(FilePath).Should().NotBe(before);
    }

    [UnprivilegedUnixFact]
    [UnsupportedOSPlatform("windows")]
    public void AFolderThatCannotBeWritten_IsAWarning()
    {
        Write("""{ "language": "ru" }""");
        SettingsStore store = Open();
        File.SetUnixFileMode(Folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            store.TrySave(store.Current with { Language = "en" }, out string? failure).Should().BeFalse();

            failure.Should().NotBeNullOrEmpty();
            store.Current.Language.Should().Be("en");
            Warnings().Should().Be(1);
        }
        finally
        {
            File.SetUnixFileMode(Folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        Open().Current.Language.Should().Be("ru");
    }

    [UnprivilegedUnixFact]
    [UnsupportedOSPlatform("windows")]
    public void AFileThatCannotBeRead_IsNotReplaced()
    {
        Write("""{ "language": "ru" }""");
        File.SetUnixFileMode(FilePath, UnixFileMode.None);
        SettingsStore store = Open();
        store.ReadProblems.Should().ContainSingle();

        store.TrySave(store.Current with { Transitions = false }, out string? failure).Should().BeFalse();

        failure.Should().NotBeNullOrEmpty();
        File.SetUnixFileMode(FilePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.ReadAllText(FilePath).Should().Be("""{ "language": "ru" }""");
    }

    [Fact]
    public void AFolderThatIsAFile_IsAWarning()
    {
        File.WriteAllText(Folder, "in the way");
        SettingsStore store = Open();

        store.TrySave(store.Current with { Language = "en" }, out string? failure).Should().BeFalse();

        failure.Should().NotBeNullOrEmpty();
        File.ReadAllText(Folder).Should().Be("in the way");
    }

    [Fact]
    public void AReasonThatHoldsHalfACharacter_DoesNotSpoilTheFile()
    {
        SettingsStore store = Open();
        var off = new ModOffRecord("fault", "threw \ud800 here", "1", 1, "t");

        store.TrySave(
            store.Current with { ModsOff = new Dictionary<string, ModOffRecord> { ["a.b"] = off } },
            out string? failure).Should().BeTrue(failure);

        SettingsStore next = Open();
        next.ReadProblems.Should().BeEmpty();
        next.Current.ModsOff.Keys.Should().Equal("a.b");
    }

    [Fact]
    public void TwoStores_OverOneFile_DoNotUndoEachOther()
    {
        SettingsStore first = Open();
        SettingsStore second = Open();

        first.TrySave(first.Current with { Language = "ru", ModsOff = Off("a.a") }, out _);
        second.TrySave(second.Current with { Transitions = false, ModsOff = Off("b.b") }, out _);

        PlayerSettings read = Open().Current;
        read.Language.Should().Be("ru");
        read.Transitions.Should().BeFalse();
        read.ModsOff.Keys.Should().BeEquivalentTo(["a.a", "b.b"]);
        Same(second.Current, read);

        // The second takes the entry of the first back, and the first, which did not change it, leaves it gone.
        var kept = new Dictionary<string, ModOffRecord>(second.Current.ModsOff);
        kept.Remove("a.a");
        second.TrySave(second.Current with { ModsOff = kept }, out _);
        first.TrySave(first.Current with { LiveBackground = false }, out _);

        first.Current.ModsOff.Keys.Should().Equal("b.b");
        Same(Open().Current, first.Current);
    }

    [Fact]
    public void WithoutAPlace_NothingIsReadOrWritten()
    {
        string[] before = Directory.GetFiles(Directory.GetCurrentDirectory(), "settings*");

        var store = new SettingsStore(null, _log);

        Same(store.Current, new PlayerSettings());
        store.ReadProblems.Should().BeEmpty();
        Warnings().Should().Be(1);
        store.TrySave(store.Current with { Language = "en" }, out string? failure).Should().BeTrue();
        failure.Should().BeNull();
        store.Current.Language.Should().Be("en");
        Directory.GetFiles(Directory.GetCurrentDirectory(), "settings*").Should().Equal(before);
        Warnings().Should().Be(1);
    }

    // Two programs that change one thing after another, while the file now and then goes away or is damaged. The
    // model holds what the file has to hold.
    [Fact]
    public void ChangesByChance_OfTwoStores_EndAsTheModelSays()
    {
        for (int seed = 0; seed < 150; seed++)
        {
            var random = new Random(seed);
            if (Directory.Exists(Folder))
                Directory.Delete(Folder, recursive: true);
            var model = new PlayerSettings();
            bool isThere = false;
            SettingsStore[] stores = [Open(), Open()];

            for (int step = 0; step < 40; step++)
            {
                if (random.Next(12) == 0 && isThere)
                {
                    if (random.Next(2) == 0)
                        File.Delete(FilePath);
                    else
                        File.WriteAllText(FilePath, "{ broken");
                    isThere = false;
                }

                SettingsStore store = stores[random.Next(2)];
                PlayerSettings before = store.Current;
                PlayerSettings next = Changed(before, random);
                store.TrySave(next, out string? failure).Should().BeTrue($"seed {seed}, step {step}: {failure}");

                if (Equal(before, next))
                    continue;
                model = isThere ? Merged(model, before, next) : next;
                isThere = true;
                Equal(store.Current, model).Should().BeTrue($"seed {seed}, step {step}: the store holds the file");
                Equal(Open().Current, model).Should().BeTrue($"seed {seed}, step {step}: the file holds the model");
            }
        }
    }

    private static PlayerSettings Changed(PlayerSettings start, Random random)
    {
        string id = $"m.{random.Next(3)}";
        var off = new Dictionary<string, ModOffRecord>(start.ModsOff);
        switch (random.Next(7))
        {
            case 0:
                return start with { Language = new[] { null, "ru", "en" }[random.Next(3)] };
            case 1:
                return start with { Transitions = !start.Transitions };
            case 2:
                return start with { LiveBackground = !start.LiveBackground };
            case 3:
                return start with { ChosenMods = start.ChosenMods.Contains(id) ? [] : [.. start.ChosenMods, id] };
            case 4:
                off[id] = new ModOffRecord("fault", "r", "1", random.Next(3), "t");
                return start with { ModsOff = off };
            case 5:
                off.Remove(id);
                return start with { ModsOff = off };
            default:
                return start;
        }
    }

    private static PlayerSettings Merged(PlayerSettings file, PlayerSettings before, PlayerSettings next)
    {
        var off = new Dictionary<string, ModOffRecord>(file.ModsOff);
        foreach ((string id, ModOffRecord record) in next.ModsOff)
        {
            if (!before.ModsOff.TryGetValue(id, out ModOffRecord? old) || old != record)
                off[id] = record;
        }
        foreach (string id in before.ModsOff.Keys.Where(id => !next.ModsOff.ContainsKey(id)))
            off.Remove(id);

        return new PlayerSettings
        {
            Language = next.Language != before.Language ? next.Language : file.Language,
            Transitions = next.Transitions != before.Transitions ? next.Transitions : file.Transitions,
            LiveBackground = next.LiveBackground != before.LiveBackground ? next.LiveBackground : file.LiveBackground,
            ChosenMods = next.ChosenMods.SequenceEqual(before.ChosenMods) ? file.ChosenMods : next.ChosenMods,
            ModsOff = off,
        };
    }

    private static bool Equal(PlayerSettings left, PlayerSettings right)
        => left.Language == right.Language && left.Transitions == right.Transitions
            && left.LiveBackground == right.LiveBackground && left.ChosenMods.SequenceEqual(right.ChosenMods)
            && left.ModsOff.Count == right.ModsOff.Count
            && left.ModsOff.All(pair => right.ModsOff.TryGetValue(pair.Key, out ModOffRecord? other) && other == pair.Value);

    private static void Same(PlayerSettings actual, PlayerSettings expected)
        => actual.Should().BeEquivalentTo(expected);

    private static Dictionary<string, ModOffRecord> Off(string id)
        => new() { [id] = new ModOffRecord("fault", "r", "1", 1, "t") };

    private SettingsStore Open() => new(Folder, _log);

    private void Write(string json)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(FilePath, json);
    }

    private JsonNode Document() => JsonNode.Parse(File.ReadAllText(FilePath))!;

    private int Warnings()
        => _log.ReadLast().Count(entry => entry.Level == EngineLogLevel.Warning && entry.Source == "settings");
}
