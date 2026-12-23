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
/// A real engine session with a real bridge on a socket of its own. Only the window is a double, and a
/// thread of the test plays the main thread. A test that gets its answer never waits for
/// <see cref="Patience"/>.
/// </summary>
internal sealed class EngineFixture : IDisposable
{
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("df-devbridge-tests-");
    private readonly ManualResetEventSlim _framesRun = new(true);
    private readonly Thread _mainThread;
    private volatile bool _stop;
    private volatile bool _framesHeld;

    /// <param name="prepare">Runs before the loop starts, when this thread still owns the world.</param>
    /// <param name="paused">Whether the bridge starts with its pause.</param>
    /// <param name="requestTimeout">Replaces the time a request waits for its thread.</param>
    internal EngineFixture(
        Action<EngineFixture>? prepare = null, bool paused = true, TimeSpan? requestTimeout = null)
    {
        SocketPath = Path.Combine(_directory.FullName, "engine.sock");
        Session = EngineComposer.CreateSession(new PresentationBridge(), EmptyDistribution, AppContext.BaseDirectory);
        World = Field<NativeWorld>(Session, "_world");
        Pipeline = Field<ModIntegrationPipeline>(Session, "_pipeline");
        prepare?.Invoke(this);
        Host = DevBridgeHost.Open(
            new DevBridgeOptions(SocketPath, paused) { RequestTimeout = requestTimeout ?? Patience },
            Session, Screen, Log);
        Session.Loop.Start();
        _mainThread = new Thread(RunFrames) { IsBackground = true };
        _mainThread.Start();
    }

    internal string SocketPath { get; }
    internal EngineSession Session { get; }

    /// <summary>For <c>prepare</c> and for posted work only.</summary>
    internal NativeWorld World { get; }
    internal ModIntegrationPipeline Pipeline { get; }
    internal DevBridgeHost Host { get; }
    internal FakeScreen Screen { get; } = new();
    internal LogLines Log { get; } = new();

    internal ToolClient Attach() => new(SocketPath);

    /// <summary>Stops the main thread between two frames, or lets it go on.</summary>
    internal void HoldFrames(bool hold)
    {
        if (!hold)
        {
            _framesRun.Set();
            return;
        }
        _framesRun.Reset();
        SpinWait.SpinUntil(() => _framesHeld, Patience).Should().BeTrue();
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

    public void Dispose()
    {
        _stop = true;
        _framesRun.Set();
        _mainThread.Join(Patience).Should().BeTrue();
        Host.Close();
        Session.Dispose();
        _directory.Delete(recursive: true);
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

    private static T Field<T>(object owner, string name)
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
