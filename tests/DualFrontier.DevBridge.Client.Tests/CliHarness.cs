using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using AwesomeAssertions;
using DualFrontier.DevBridge.Cli;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Tests.Fakes;

namespace DualFrontier.DevBridge.Client.Tests;

/// <summary>The command line run in this process, with a fake engine behind it.</summary>
internal sealed class CliHarness : IDisposable
{
    private readonly TempDirectory _state = new();
    private Action<FakeEngine>? _prepare;
    private FakeEngine? _engine;
    private ProcessIdentity?[] _processes = [];

    public FakeLaunch Launch { get; } = new();

    public FakeEngine Engine => _engine!;

    public string State => _state.Path;

    /// <summary>A last change to how the engine is started.</summary>
    public Func<EngineProcessOptions, EngineProcessOptions>? Alter { get; set; }

    /// <summary>The directory of the run that is kept.</summary>
    public string RunDirectory
    {
        get
        {
            using JsonDocument document = JsonDocument.Parse(System.IO.File.ReadAllText(File("engine.json")));
            return document.RootElement.GetProperty("RunDirectory").GetString()!;
        }
    }

    public string File(string name) => Path.Combine(_state.Path, name);

    public void Script(Action<FakeEngine> prepare) => _prepare = prepare;

    public async Task<(int Exit, string Output)> RunAsync(params string[] args)
    {
        StringWriter output = new();
        CliContext context = new()
        {
            Output = output,
            CurrentDirectory = _state.Path,
            StateDirectory = _state.Path,
            Prepare = Prepare,
        };
        int exit = await CliApp.RunAsync(args, context);
        return (exit, output.ToString());
    }

    public async Task<JsonElement> JsonAsync(int expectedExit, params string[] args)
    {
        (int exit, string output) = await RunAsync([.. args, "--json"]);
        exit.Should().Be(expectedExit, output);
        return JsonDocument.Parse(output).RootElement.Clone();
    }

    public async Task StartAsync(params string[] options)
    {
        (int exit, string output) = await RunAsync(["start", .. options]);
        exit.Should().Be(0, output);
        _processes = Processes();
    }

    /// <summary>The keeper, the engine and the display of the kept run.</summary>
    public ProcessIdentity?[] Processes()
    {
        using JsonDocument state = JsonDocument.Parse(System.IO.File.ReadAllText(File("engine.json")));
        EngineRun run = EngineRun.Open(
            state.RootElement.GetProperty("RunDirectory").GetString()!,
            new ProcessIdentity(
                state.RootElement.GetProperty("KeeperPid").GetInt32(),
                state.RootElement.GetProperty("KeeperStart").GetUInt64()));
        return [run.Keeper, run.Engine, run.Display];
    }

    public void Dispose()
    {
        // A run that a failed test left behind ends with the test.
        if (System.IO.File.Exists(File("engine.json")))
        {
            _processes = [.. _processes, .. Processes()];
        }

        foreach (ProcessIdentity? process in _processes)
        {
            process?.Kill();
        }

        _engine?.Dispose();
        Launch.Dispose();
        _state.Dispose();
    }

    private EngineProcessOptions Prepare(EngineProcessOptions options)
    {
        EngineProcessOptions fake = Launch.Options(options.Paused, options.UseGpu) with
        {
            RunDirectory = options.RunDirectory,
            StartTimeout = options.StartTimeout,
            Client = options.Client,
        };
        PrivateDirectory.Create(options.RunDirectory);
        if (!Launch.EndsAtOnce)
        {
            _engine = new FakeEngine(Path.Combine(options.RunDirectory, "s"))
            {
                Quit = () => Launch.Exit(0), Paused = options.Paused ? 1 : 0,
            };
            _prepare?.Invoke(_engine);
        }
        return Alter?.Invoke(fake) ?? fake;
    }
}
