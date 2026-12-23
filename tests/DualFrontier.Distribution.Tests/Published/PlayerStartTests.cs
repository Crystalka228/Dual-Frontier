using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Distribution.Tests.Published;

/// <summary>
/// The folder a player gets, started as a player starts it, from a directory that is not of the game. Whole it
/// shows colonists that move, until its window is closed. With something missing it says what in one line and ends.
/// </summary>
public sealed class PlayerStartTests(VirtualScreen screen) : IClassFixture<VirtualScreen>
{
    // A start or an end is a matter of a second; the limit only stops a hang.
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(1);

    [PublishedFact(PublishedKind.Player, starts: true)]
    public async Task TheWholeGame_ShowsAColonyThatMoves_UntilItsWindowIsClosed()
    {
        using var copy = new GameCopy(PublishedKind.Player);
        using RunningGame game = copy.Start(screen.Name);

        // The picture of the build with the bridge says nothing of this one: its main loop is compiled apart.
        await UntilAsync(game, "show more than one colour", () => HasColours(GameWindow.Look(screen.Name)));
        // The first pictures also differ because the colony is still arriving in them.
        await Task.Delay(TimeSpan.FromSeconds(1));
        byte[] first = GameWindow.Look(screen.Name);
        await UntilAsync(game, "show a colonist that has moved", () => HasMoved(first, GameWindow.Look(screen.Name)));
        await UntilAsync(game, "take the message to close", () => GameWindow.AskToClose(screen.Name));
        (int exitCode, List<string> output, List<string> errors) = await game.EndAsync(Limit);

        exitCode.Should().Be(0, string.Join('\n', errors));
        output.Should().NotBeEmpty().And.OnlyContain(line => line.StartsWith("[INFO]"));
        errors.Should().ContainSingle().Which.Should().StartWith("[SHUTDOWN]").And.Contain(", 0 warning(s)");
    }

    /// <summary>
    /// The colony stands still while the player is elsewhere. It has moved before without any focus, so the pause
    /// comes from the loss alone.
    /// </summary>
    [PublishedFact(PublishedKind.Player, starts: true)]
    public async Task WithoutTheFocusItHad_TheColonyStandsStill_UntilTheFocusComesBack()
    {
        using var copy = new GameCopy(PublishedKind.Player);
        using RunningGame game = copy.Start(screen.Name);
        await UntilAsync(game, "show more than one colour", () => HasColours(GameWindow.Look(screen.Name)));
        await Task.Delay(TimeSpan.FromSeconds(1));
        byte[] first = GameWindow.Look(screen.Name);
        await UntilAsync(game, "move without the focus", () => HasMoved(first, GameWindow.Look(screen.Name)));

        await UntilAsync(game, "take the focus", () => GameWindow.Focus(screen.Name, focused: true));
        byte[] focused = GameWindow.Look(screen.Name);
        await UntilAsync(game, "move with the focus", () => HasMoved(focused, GameWindow.Look(screen.Name)));
        await UntilAsync(game, "lose the focus", () => GameWindow.Focus(screen.Name, focused: false));

        // The tick in progress ends first, and what it did has still to be drawn.
        await Task.Delay(TimeSpan.FromSeconds(1));
        byte[] still = GameWindow.Look(screen.Name);
        await Task.Delay(TimeSpan.FromSeconds(3));
        HasMoved(still, GameWindow.Look(screen.Name)).Should().BeFalse("nobody looks at it");

        await UntilAsync(game, "take the focus again", () => GameWindow.Focus(screen.Name, focused: true));
        await UntilAsync(game, "move again", () => HasMoved(still, GameWindow.Look(screen.Name)));
        await UntilAsync(game, "take the message to close", () => GameWindow.AskToClose(screen.Name));
        (await game.EndAsync(Limit)).ExitCode.Should().Be(0);
    }

    [PublishedFact(PublishedKind.Player, starts: true)]
    public Task WithoutTheNativeLibrary_ItNamesTheLibrary() => Refuses(
        folder => File.Delete(Path.Combine(folder, "DualFrontier.Core.Native.so")),
        "DualFrontier.Core.Native.so");

    [PublishedFact(PublishedKind.Player, starts: true)]
    public Task WithoutOneRootMod_ItNamesTheMod() => Refuses(
        folder => Directory.Delete(Path.Combine(folder, "mods", "DualFrontier.Mod.Vanilla.Magic"), recursive: true),
        "dualfrontier.vanilla.magic");

    [PublishedFact(PublishedKind.Player, starts: true)]
    public Task WithoutItsAssets_ItNamesTheFolder() => Refuses(
        folder => Directory.Delete(Path.Combine(folder, "assets"), recursive: true),
        "assets");

    [PublishedFact(PublishedKind.Player, starts: true)]
    public Task WithoutTheAtlasOfItsLetters_ItNamesTheFile() => Refuses(
        folder => File.Delete(Path.Combine(folder, "assets", "fonts", "ui.dfatlas")),
        "ui.dfatlas");

    [PublishedFact(PublishedKind.Player, starts: true)]
    public Task WithABrokenGameManifest_ItNamesTheManifest() => Refuses(
        folder => File.WriteAllText(Path.Combine(folder, "game.manifest.json"), "{ \"manifestVersion\": "),
        "game.manifest.json");

    [PublishedFact(PublishedKind.Player, starts: true)]
    public Task WithoutOneGameAssembly_ItNamesTheAssembly() => Refuses(
        folder => File.Delete(Path.Combine(folder, "DualFrontier.Systems.dll")),
        "DualFrontier.Systems.dll");

    [PublishedFact(PublishedKind.Player, starts: true)]
    public Task WithoutADisplay_ItNamesTheDisplay() => Refuses(
        _ => { },
        ":no-such-display",
        display: ":no-such-display");

    private async Task Refuses(Action<string> breakFolder, string name, string? display = null)
    {
        using var copy = new GameCopy(PublishedKind.Player);
        breakFolder(copy.Folder);

        using RunningGame game = copy.Start(display ?? screen.Name);
        (int exitCode, _, List<string> errors) = await game.EndAsync(Limit);

        string all = string.Join('\n', errors);
        exitCode.Should().Be(1, all);
        // The name of the missing thing is held and not the sentence around it. Beside the refusal only the session
        // may say that it was closed: a stack is not for a player.
        errors.Where(line => !line.StartsWith("[SHUTDOWN]")).Should().ContainSingle(all)
            .Which.Should().StartWith("[CANNOT START] ").And.Contain(name);
    }

    // The sky alone is one colour.
    private static bool HasColours(byte[] pixels)
        => MemoryMarshal.Cast<byte, int>(pixels) is { Length: > 0 } all && all.IndexOfAnyExcept(all[0]) >= 0;

    private static bool HasMoved(byte[] before, byte[] now)
        => now.Length == before.Length && !now.AsSpan().SequenceEqual(before);

    private static async Task UntilAsync(RunningGame game, string what, Func<bool> done)
    {
        Stopwatch clock = Stopwatch.StartNew();
        while (!done())
        {
            game.HasEnded.Should().BeFalse($"it has to {what} first");
            clock.Elapsed.Should().BeLessThan(Limit, $"the game has to {what}");
            await Task.Delay(100);
        }
    }
}
