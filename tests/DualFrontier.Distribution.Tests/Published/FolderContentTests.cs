using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using AwesomeAssertions.Execution;
using Xunit;

namespace DualFrontier.Distribution.Tests.Published;

/// <summary>What lies in a published folder, without starting it.</summary>
public sealed class FolderContentTests
{
    private static readonly PublishedFolder Game = PublishedFolder.Of(PublishedKind.Player);

    [PublishedFact(PublishedKind.Player)]
    public void TheGame_IsExactlyTheseFiles()
        => HoldsExactly(Game, PublishedFiles.OfThePlayer);

    [PublishedFact(PublishedKind.WithTheBridge)]
    public void TheGameWithTheBridge_IsExactlyTheseFiles()
        => HoldsExactly(PublishedFolder.Of(PublishedKind.WithTheBridge), PublishedFiles.WithTheBridge);

    /// <summary>
    /// Every file is searched, so that a part of the bridge is found wherever it hides: as an assembly, in the
    /// dependency file, as a flag or a grant in an assembly, as an export of the native library.
    /// </summary>
    [PublishedFact(PublishedKind.Player)]
    public void NoFileOfTheGame_NamesTheDevelopmentBridge()
    {
        // This one declares the calls of the bridge in every build (IDENTITY_AND_ABI_CONTRACT section 3.7). Without
        // the library behind them they do nothing, and finding them here shows that the search finds.
        const string Declares = "DualFrontier.Core.Interop.dll";

        Game.Files().Where(NamesTheBridge).Should().Equal(Declares);
    }

    /// <summary>The same search over the folder that has the bridge, so that no search above is a dead one.</summary>
    [PublishedFact(PublishedKind.WithTheBridge)]
    public void TheSearchForTheBridge_FindsEachPlaceItCanHideIn()
    {
        PublishedFolder bridge = PublishedFolder.Of(PublishedKind.WithTheBridge);

        bridge.Files().Where(file => NamesTheBridge(bridge, file)).Should().BeEquivalentTo(
            "DualFrontier.DevBridge.dll", "DualFrontier.Launcher.deps.json", "DualFrontier.Launcher.dll",
            "DualFrontier.Application.dll", "DualFrontier.Core.Native.so", "DualFrontier.Core.Interop.dll");
    }

    /// <summary>
    /// The mods that the game consists of stay as they are until it ends (MOD_OS_ARCHITECTURE section 9.7,
    /// hot-reload-disabled mods). The others are there to be switched while it runs.
    /// </summary>
    [PublishedFact(PublishedKind.Player)]
    public void OnlyTheOptionalMods_CanBeSwitchedWhileTheGameRuns()
    {
        Dictionary<string, bool> reloaded = Game.Files()
            .Where(file => Path.GetFileName(file) == "mod.manifest.json")
            .ToDictionary(file => file, file =>
            {
                using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(Game.Path, file)));
                return manifest.RootElement.GetProperty("hotReload").GetBoolean();
            });

        reloaded.Should().HaveCountGreaterThan(2);
        reloaded.Where(mod => mod.Value).Select(mod => mod.Key).Should().BeEquivalentTo(
            "mods/dualfrontier.weather.contracts/mod.manifest.json", "mods/DualFrontier.Mod.Weather/mod.manifest.json");
    }

    private static void HoldsExactly(PublishedFolder folder, IReadOnlyList<string> expected)
    {
        List<string> files = folder.Files();

        // As text, because the message of a collection names one item only.
        using var both = new AssertionScope();
        string.Join(' ', expected.Except(files)).Should().BeEmpty("a file that is listed must be there");
        string.Join(' ', files.Except(expected)).Should().BeEmpty("a file that is there must be listed in PublishedFiles");
    }

    private static bool NamesTheBridge(string file) => NamesTheBridge(Game, file);

    private static bool NamesTheBridge(PublishedFolder folder, string file)
    {
        if (file.Contains("DevBridge", StringComparison.OrdinalIgnoreCase))
            return true;
        byte[] content = File.ReadAllBytes(Path.Combine(folder.Path, file));
        // Names stand in UTF-8 and the literals of an assembly in UTF-16, which can begin at an odd byte.
        return new[]
        {
            Encoding.Latin1.GetString(content),
            Encoding.Unicode.GetString(content),
            Encoding.Unicode.GetString(content, 1, Math.Max(content.Length - 1, 0)),
        }.Any(text => text.Contains("DevBridge", StringComparison.OrdinalIgnoreCase)
            || text.Contains("dev-bridge", StringComparison.OrdinalIgnoreCase));
    }
}
