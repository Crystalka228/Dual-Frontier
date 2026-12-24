using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using DualFrontier.Application.Bridge;
using DualFrontier.Application.Distribution;
using DualFrontier.Application.Loop;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Distribution;
using DualFrontier.Launcher;
using DualFrontier.Runtime.Input;
using DualFrontier.Runtime.Window;
using Xunit;

namespace DualFrontier.Runtime.Tests;

/// <summary>
/// The mod menu goes on in the frames of the game (MOD_OS_ARCHITECTURE section 9.2, hot reload through the menu):
/// nobody waits for the simulation, so a session opens in a later frame than the one that asked for it.
/// </summary>
public sealed class MenuFrameTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    /// <summary>
    /// The simulation is kept busy when the key arrives, so the session cannot open at once and only a later frame
    /// can open it.
    /// </summary>
    [Fact]
    public async Task AMenuAskedForDuringATick_OpensInALaterFrame_AndItsCommitEndsInOne()
    {
        using var folder = new TempDirectory();
        using EngineSession session = EngineComposer.CreateSession(new PresentationBridge(), Nothing(), folder.Path);
        ModMenuController mods = session.Controller;
        var queue = new InputEventQueue();
        var input = new InputRouter(queue, new KeysOfTheMenu(mods));
        using var busy = new ManualResetEventSlim();
        session.Loop.Start();
        SimulationWork<bool> tick = session.Loop.Post(() => busy.Wait(Patience));

        queue.Enqueue(new KeyPressedEvent(Key.F10));
        Program.BetweenFrames(input, mods);
        Program.BetweenFrames(input, mods);
        mods.State.Should().Be(ModMenuState.WaitingForTick, "a frame does not wait for the simulation");

        busy.Set();
        (await tick.Completion).Should().BeTrue();
        FramesUntil(input, mods, ModMenuState.Editing);
        session.Loop.PauseOwners.Should().Be(PauseOwners.Engine);

        queue.Enqueue(new KeyPressedEvent(Key.Enter));
        FramesUntil(input, mods, ModMenuState.Closed);
        mods.LastCommit!.Success.Should().BeTrue();
        session.Loop.PauseOwners.Should().Be(PauseOwners.None);
    }

    private static void FramesUntil(InputRouter input, ModMenuController mods, ModMenuState state)
    {
        long start = Stopwatch.GetTimestamp();
        do
        {
            Program.BetweenFrames(input, mods);
            Stopwatch.GetElapsedTime(start).Should().BeLessThan(Patience, $"the menu has to be {state}");
        }
        while (mods.State != state);
    }

    private static DistributionManifest Nothing() => new(
        ManifestVersion: DistributionManifest.SupportedVersion,
        Product: new ProductInfo("tests.frame", "Frame Tests", "1.0.0"),
        RootMods: [],
        Scenario: new ScenarioConfig(
            Id: "empty", WorldSeed: 0, MapWidth: 8, MapHeight: 8, ObstacleCount: 0, ObstacleSeed: 0, FactorySeed: 0,
            ItemFactorySeed: 0, Counts: new ScenarioCounts(0, 0, 0, 0, 0)),
        AssetRoots: [],
        SaveNamespace: "tests.frame",
        MinEngineCapabilities: []);

    /// <summary>What a screen does with the controller, without a screen: F10 opens, Enter commits.</summary>
    private sealed class KeysOfTheMenu(ModMenuController mods) : IInputScreen
    {
        public bool IsOpen => mods.State != ModMenuState.Closed;

        public void Take(IInputEvent input)
        {
            if (input is KeyPressedEvent { Key: Key.F10 })
                mods.BeginEditing();
            else if (input is KeyPressedEvent { Key: Key.Enter })
                mods.BeginCommit();
        }
    }
}
