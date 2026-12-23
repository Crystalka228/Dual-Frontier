using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using DualFrontier.DevBridge.Client.Engine;

namespace DualFrontier.DevBridge.Client.Tests.Fakes;

/// <summary>Starts the <see cref="StandInEngine"/> in a directory of its own, without a front end.</summary>
internal sealed class FakeLaunch : IDisposable
{
    private readonly TempDirectory _directory = new();
    private readonly StandInEngine _engine;

    public FakeLaunch() => _engine = new StandInEngine(_directory.Path);

    public string Directory => _directory.Path;

    public string RunDirectory => _directory.File("run");

    public FakeEngine Engine => _engine.Bridge;

    public string Seen => _engine.Seen;

    public EngineProcessOptions Options(bool paused = false, bool gpu = false) => new()
    {
        RunDirectory = RunDirectory,
        DisplayCommand = ["bash", _engine.DisplayScript],
        EngineCommand = ["bash", _engine.EngineScript],
        Paused = paused,
        UseGpu = gpu,
    };

    /// <summary>Starts with a fake engine that answers on the run's socket and ends on QUIT.</summary>
    public async Task<EngineStart> StartAsync(EngineProcessOptions? options = null, Action<FakeEngine>? prepare = null)
    {
        ServeNext(prepare);
        return await EngineProcess.StartAsync(options ?? Options());
    }

    /// <inheritdoc cref="StandInEngine.ServeNext"/>
    public void ServeNext(Action<FakeEngine>? prepare = null) => _engine.ServeNext(prepare);

    /// <inheritdoc cref="StandInEngine.Exit"/>
    public void Exit(int code) => _engine.Exit(code);

    /// <summary>The processes of a run still alive, of the display and the engine.</summary>
    public static List<int> Alive(params ProcessIdentity?[] processes)
    {
        List<int> alive = new();
        foreach (ProcessIdentity? process in processes)
        {
            if (process is { IsAlive: true })
            {
                alive.Add(process.Value.Pid);
            }
        }

        return alive;
    }

    public static async Task<bool> GoneAsync(params ProcessIdentity?[] processes)
    {
        Stopwatch clock = Stopwatch.StartNew();
        while (Alive(processes).Count > 0)
        {
            if (clock.Elapsed > TimeSpan.FromMinutes(2))
            {
                return false;
            }

            await Task.Delay(50);
        }

        return true;
    }

    public void Dispose()
    {
        // Whatever a failed test left behind ends with the test.
        Exit(1);
        _engine.Dispose();
        _directory.Dispose();
    }
}
