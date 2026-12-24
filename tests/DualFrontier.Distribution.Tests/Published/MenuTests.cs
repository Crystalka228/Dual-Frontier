using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using DualFrontier.DevBridge.Client;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Imaging;
using DualFrontier.DevBridge.Client.Replies;
using Xunit;

namespace DualFrontier.Distribution.Tests.Published;

/// <summary>
/// The mod menu of the published game, used by its keys and compared with pictures, on the software driver. The
/// language is fixed and the camera looks beside the map, so that a picture holds the menu and the sky and no
/// colonist. How to renew the references stands in the MODULE.md of the distribution.
/// </summary>
public sealed class MenuTests
{
    private const string Weather = "dualfrontier.weather";
    private const string Faulty = "tests.faulty";

    /// <summary>
    /// More than the rounding of a colour: the edge of a letter comes from a distance in the atlas, and two versions of
    /// the driver interpolate it differently. A letter that is missing or moved differs by far more.
    /// </summary>
    private const int Tolerance = 8;

    // A transition and a notice end by themselves, so a picture is waited for. The limit only stops a hang.
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(1);

    [PublishedFact(PublishedKind.WithTheBridge, starts: true)]
    public async Task Weather_IsSwitchedOnInTheMenu_WorksInTheColony_AndIsSwitchedOffAgain()
    {
        using var copy = new GameCopy(PublishedKind.WithTheBridge);
        await using Game game = await Game.StartAsync(copy);
        (byte, byte, byte) clearSky = await game.SkyAsync();

        await game.OpenTheMenuAsync();
        await game.PressAsync("Space");
        await game.UntilItLooksLikeAsync("menu.png");
        await game.PressAsync("Enter");
        await game.UntilTheLogSaysAsync($"the mods were changed: on: {Weather}");
        (await game.StatusAsync()).Systems.Should().Contain(system => system.Owner == "mod." + Weather);

        // The weather changes for the first time after ten seconds of the colony, and it colours the sky.
        await game.StepAsync(400);
        (await game.SkyAsync()).Should().NotBe(clearSky);

        await game.OpenTheMenuAsync();
        await game.PressAsync("Space", "Enter");
        await game.UntilTheLogSaysAsync($"the mods were changed: off: {Weather}");
        await game.StepAsync(30);
        (await game.SkyAsync()).Should().Be(clearSky);
        EngineStatus status = await game.StatusAsync();
        status.Systems.Should().NotContain(system => system.Owner == "mod." + Weather);
        status.Degraded.Should().BeFalse();
        (await game.EndAsync()).Should().Be(0);
    }

    [PublishedFact(PublishedKind.WithTheBridge, starts: true)]
    public async Task AModThatBreaks_ShowsItsMark_AndTheMenuItsReason()
    {
        using var copy = new GameCopy(PublishedKind.WithTheBridge);
        string mod = Directory.CreateDirectory(Path.Combine(copy.Folder, "mods", "FaultyPump")).FullName;
        foreach (string file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Fixture.FaultyMod")))
            File.Copy(file, Path.Combine(mod, Path.GetFileName(file)));
        await using Game game = await Game.StartAsync(copy);

        await game.OpenTheMenuAsync();
        await game.PressAsync("Space", "Enter");
        await game.UntilTheLogSaysAsync($"the mods were changed: on: {Faulty}");
        await game.StepAsync(5);
        (await game.StatusAsync()).Mods.Should().ContainSingle(state => state.Fault != null).Which.Id.Should().Be(Faulty);
        await game.UntilItLooksLikeAsync("mark-of-a-fault.png");

        await game.PressAsync("F10");
        await game.UntilItLooksLikeAsync("menu-with-a-fault.png");

        // The mark goes with the look at the reason, and the mod with the next change.
        await game.PressAsync("Enter");
        await game.UntilTheLogSaysAsync($"at fault: {Faulty}");
        (await game.StatusAsync()).Degraded.Should().BeFalse();

        await game.PressAsync("F10");
        (await game.EndAsync()).Should().Be(0, "a game can end with its menu open");
    }

    /// <summary>A started game with the bridge, paused at its first tick and in Russian.</summary>
    private sealed class Game : IAsyncDisposable
    {
        private readonly EngineRun _run;
        private readonly DevBridgeClient _client;

        private Game(EngineRun run, DevBridgeClient client)
        {
            _run = run;
            _client = client;
        }

        public static async Task<Game> StartAsync(GameCopy copy)
        {
            EngineStart start = await EngineProcess.StartAsync(new EngineProcessOptions
            {
                RunDirectory = copy.Elsewhere,
                EngineCommand =
                [
                    "env", "DUALFRONTIER_LANGUAGE=ru", DotnetHost.Path, Path.Combine(copy.Folder, LauncherLocator.LauncherDll),
                ],
                Paused = true,
                StartTimeout = Limit,
            });
            start.Started.Should().BeTrue(start.Refusal ?? $"{start.Failure}");
            var game = new Game(start.Run!, start.Client!);
            Value(await game._client.SetCameraAsync(-100_000, -100_000, 1f));
            return game;
        }

        public async Task PressAsync(params string[] keys)
        {
            foreach (string key in keys)
            {
                InputSent sent = Value(await _client.SendKeyAsync(KeyInput.Read(key, action: null, modifiers: null, count: null)));
                sent.Taken.Should().BeGreaterThan(0, $"the menu takes {key}");
            }
        }

        /// <summary>
        /// Opens the menu and waits for its list, which comes when the tick in progress has ended; a key before that
        /// is dropped. A step is work for the simulation behind the one the menu waits for, so its refusal says that the
        /// list is there in the frame that takes the next key.
        /// </summary>
        public async Task OpenTheMenuAsync()
        {
            await PressAsync("F10");
            (await _client.StepAsync(1)).IsOk.Should().BeFalse("the menu holds the game");
        }

        public async Task StepAsync(int ticks) => Value(await _client.StepAsync(ticks));

        public async Task<EngineStatus> StatusAsync() => Value(await _client.StatusAsync());

        /// <summary>The colour of the sky, in a corner where the menu writes nothing.</summary>
        public async Task<(byte, byte, byte)> SkyAsync()
        {
            FrameImage picture = Value(await _client.CaptureFrameAsync());
            int at = ((picture.Height - 2) * picture.Width + 2) * 3;
            return (picture.Rgb[at], picture.Rgb[at + 1], picture.Rgb[at + 2]);
        }

        public async Task UntilTheLogSaysAsync(string text)
        {
            Stopwatch clock = Stopwatch.StartNew();
            while (Value(await _client.LogTailAsync(10, text)).Count == 0)
            {
                clock.Elapsed.Should().BeLessThan(Limit, $"the log has to say '{text}'");
                await Task.Delay(50);
            }
        }

        public async Task UntilItLooksLikeAsync(string reference)
        {
            FrameImage wanted = FrameImage.LoadPng(
                Path.Combine(Repository.Root, "tests", "DualFrontier.Distribution.Tests", "Published", reference));
            Stopwatch clock = Stopwatch.StartNew();
            while (true)
            {
                FrameImage picture = Value(await _client.CaptureFrameAsync());
                ImageComparison comparison = ImageComparison.Compare(wanted, picture, Tolerance);
                if (comparison.Matches(maxDifferentPixels: 0))
                    return;
                if (clock.Elapsed < Limit / 3)
                {
                    await Task.Delay(100);
                    continue;
                }

                string seen = Path.Combine(AppContext.BaseDirectory, Path.ChangeExtension(reference, ".seen.png"));
                picture.SavePng(seen);
                comparison.Difference?.SavePng(Path.ChangeExtension(seen, ".difference.png"));
                Assert.Fail($"The picture is not that of {reference}: {comparison.Summary}. It is at {seen}");
            }
        }

        /// <summary>Asks the game to end and gives its exit code.</summary>
        public async Task<int?> EndAsync()
        {
            Value(await _client.QuitAsync());
            return await _run.WaitForExitAsync(Limit);
        }

        public async ValueTask DisposeAsync()
        {
            await _client.DisposeAsync();
            await _run.DisposeAsync();
        }

        private static T Value<T>(BridgeResult<T> answer)
        {
            answer.IsOk.Should().BeTrue(answer.Message);
            return answer.Value!;
        }
    }
}
