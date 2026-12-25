using System;
using System.IO;
using System.Reflection;
using System.Threading;
using AwesomeAssertions;
using DualFrontier.Application.Bridge;
using DualFrontier.Application.Distribution;
using DualFrontier.Application.Loop;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Distribution;
using DualFrontier.Core.Interop;

namespace DualFrontier.DevBridge.Tests.Bridge;

/// <summary>
/// A real bridge on a socket of its own, with a real engine session behind it, or several one after the other.
/// Only the window is a double, and a thread of the test plays the main thread. A test that gets its answer never waits for
/// <see cref="Patience"/>.
/// </summary>
internal sealed class EngineFixture : IDisposable
{
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    private readonly TempDirectory _directory = new();
    private readonly ManualResetEventSlim _framesRun = new(true);
    private readonly Thread _mainThread;
    private volatile bool _stop;
    private volatile bool _framesHeld;
    private EngineSession? _session;

    /// <param name="prepare">Runs before the loop starts, when this thread still owns the world.</param>
    /// <param name="paused">Whether the bridge starts with its pause.</param>
    /// <param name="requestTimeout">Replaces the time a request waits for its thread.</param>
    /// <param name="simulate">False leaves the simulation thread out: the test calls <see cref="RunGap"/>.</param>
    /// <param name="scene">False opens the bridge without a scene; see <see cref="StartScene"/>.</param>
    /// <param name="inMenu">Whether the bridge is told that the engine starts in its menu.</param>
    internal EngineFixture(
        Action<EngineFixture>? prepare = null, bool paused = true, TimeSpan? requestTimeout = null,
        bool simulate = true, bool scene = true, bool inMenu = false)
    {
        SocketPath = _directory.File("engine.sock");
        var options = new DevBridgeOptions(SocketPath, paused, inMenu) { RequestTimeout = requestTimeout ?? Patience };
        if (scene)
        {
            _session = NewSession();
            prepare?.Invoke(this);
            Host = DevBridgeHost.Open(options, Session, Screen, Log);
            if (simulate)
                Session.Loop.Start();
        }
        else
        {
            Host = DevBridgeHost.Open(options, Screen, Log);
        }
        _mainThread = new Thread(RunFrames) { IsBackground = true };
        _mainThread.Start();
    }

    internal string SocketPath { get; }
    internal EngineSession Session => _session ?? throw new InvalidOperationException("No scene runs.");

    /// <summary>For <c>prepare</c> and for posted work only.</summary>
    internal NativeWorld World => Field<NativeWorld>(Session, "_world");
    internal ModIntegrationPipeline Pipeline => Field<ModIntegrationPipeline>(Session, "_pipeline");
    internal DevBridgeHost Host { get; }
    internal FakeScreen Screen { get; } = new();
    internal LogLines Log { get; } = new();

    internal ToolClient Attach() => new(SocketPath);

    /// <summary>Stops the main thread between two frames, or lets it go on.</summary>
    internal void HoldFrames(bool hold)
    {
        if (!hold)
        {
            // Until the thread has seen it, a new hold would take the old one for its own.
            _framesRun.Set();
            SpinWait.SpinUntil(() => !_framesHeld, Patience).Should().BeTrue();
            return;
        }
        _framesRun.Reset();
        SpinWait.SpinUntil(() => _framesHeld, Patience).Should().BeTrue();
    }

    /// <summary>Starts a scene as the application does, between two frames.</summary>
    internal void StartScene(bool simulate = true)
    {
        HoldFrames(true);
        _session = NewSession();
        Host.Attach(_session);
        if (simulate)
            _session.Loop.Start();
        HoldFrames(false);
    }

    /// <summary>Ends the scene as the application does: the bridge lets go of it first.</summary>
    internal void EndScene()
    {
        HoldFrames(true);
        Host.Detach();
        Session.Dispose();
        _session = null;
        HoldFrames(false);
    }

    internal static EngineSession NewSession()
        => EngineComposer.CreateSession(new PresentationBridge(), EmptyDistribution, AppContext.BaseDirectory);

    /// <summary>From the next frame on no frame is shown, or every one is again.</summary>
    internal void LoseFrames(bool lose)
    {
        HoldFrames(true);
        Screen.FramesToLose = lose ? int.MaxValue : 0;
        HoldFrames(false);
    }

    /// <summary>Keeps the simulation thread busy until the result is disposed.</summary>
    internal SimulationBlock BlockSimulation() => new(Session.Loop);

    /// <summary>Runs work on the simulation thread and waits for its answer.</summary>
    internal T OnSimulation<T>(Func<T> body)
    {
        SimulationWork<T> work = Session.Loop.Post(body);
        work.Completion.Wait(Patience).Should().BeTrue();
        return work.Completion.Result;
    }

    /// <summary>
    /// Runs the posted work on this thread, as the simulation thread does between two ticks. What would
    /// leave that thread and end the process comes out here.
    /// </summary>
    internal void RunGap()
        => typeof(GameLoop).GetMethod("MustStandStill", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(Session.Loop, BindingFlags.DoNotWrapExceptions, null, null, null);

    /// <summary>Makes every tick from now on throw a <see cref="NullReferenceException"/>.</summary>
    internal void BreakTheTick()
        => typeof(GameLoop).GetField("_bridge", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(Session.Loop, null);

    public void Dispose()
    {
        _stop = true;
        _framesRun.Set();
        _mainThread.Join(Patience).Should().BeTrue();
        Host.Close();
        _session?.Dispose();
        _directory.Dispose();
    }

    private void RunFrames()
    {
        while (!_stop)
        {
            while (!_framesRun.IsSet)
            {
                _framesHeld = true;
                Thread.Sleep(1);
            }
            _framesHeld = false;
            Host.ServeMainThread();
            Screen.DrawFrame();
            Thread.Sleep(1);
        }
    }

    internal static T Field<T>(object owner, string name)
        => (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    private static readonly DistributionManifest EmptyDistribution = new(
        ManifestVersion: DistributionManifest.SupportedVersion,
        Product: new ProductInfo("tests.devbridge", "Bridge Tests", "1.0.0"),
        RootMods: Array.Empty<string>(),
        Scenario: new ScenarioConfig("empty", 0, 8, 8, 0, 0, 0, 0, new ScenarioCounts(0, 0, 0, 0, 0)),
        AssetRoots: Array.Empty<string>(),
        SaveNamespace: "tests.devbridge",
        MinEngineCapabilities: Array.Empty<string>());
}

/// <summary>Work that holds the simulation thread. It gives up after the patience of the fixture.</summary>
internal sealed class SimulationBlock : IDisposable
{
    private readonly ManualResetEventSlim _release = new();
    private readonly SimulationWork<int> _work;

    internal SimulationBlock(GameLoop loop)
    {
        var begun = new ManualResetEventSlim();
        _work = loop.Post(() =>
        {
            begun.Set();
            _release.Wait(EngineFixture.Patience);
            return 0;
        });
        begun.Wait(EngineFixture.Patience).Should().BeTrue();
    }

    internal bool StillHolds => !_work.Completion.IsCompleted;

    public void Dispose() => _release.Set();
}
