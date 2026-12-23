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

    public FakeLaunch Launch { get; } = new();

    public FakeEngine Engine => _engine!;

    public string State => _state.Path;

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
    }

    public void Dispose()
    {
        // A run that a failed test left behind ends with the test.
        string state = File("engine.json");
        if (System.IO.File.Exists(state))
        {
            using JsonDocument document = JsonDocument.Parse(System.IO.File.ReadAllText(state));
            EngineRun.Open(
                    document.RootElement.GetProperty("RunDirectory").GetString()!,
                    new ProcessIdentity(
                        document.RootElement.GetProperty("KeeperPid").GetInt32(),
                        document.RootElement.GetProperty("KeeperStart").GetUInt64()))
                .Kill();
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
        _engine = new FakeEngine(Path.Combine(options.RunDirectory, "s")) { Quit = () => Launch.Exit(0) };
        _prepare?.Invoke(_engine);
        return fake;
    }
}
