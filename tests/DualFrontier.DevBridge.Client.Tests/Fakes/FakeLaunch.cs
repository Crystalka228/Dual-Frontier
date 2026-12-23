using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using DualFrontier.DevBridge.Client.Engine;

namespace DualFrontier.DevBridge.Client.Tests.Fakes;

/// <summary>
/// Shell scripts in place of Xvfb and the Launcher, and a fake engine on the socket of the run. The
/// engine script lives until the test writes the exit code it should end with.
/// </summary>
internal sealed class FakeLaunch : IDisposable
{
    private readonly TempDirectory _directory = new();
    private FakeEngine? _engine;

    public FakeLaunch()
    {
        File.WriteAllText(_directory.File("display.sh"), "printf '7\\n' >&4\nexec sleep 600\n");
        File.WriteAllText(
            _directory.File("engine.sh"),
            "d=$1; shift\n" +
            "{ echo \"DISPLAY=$DISPLAY\"; echo \"LVP=${VK_LOADER_DRIVERS_SELECT-unset}\"; " +
            "echo \"SW=${MESA_VK_WSI_DEBUG-unset}\"; echo \"WAYLAND=${WAYLAND_DISPLAY-unset}\"; echo \"ARGS=$*\"; } >\"$d/seen\"\n" +
            "echo '[Mod:a] loaded'\n" +
            "if [[ -e $d/ignore-term ]]; then trap '' TERM INT; fi\n" +
            "while [[ ! -s $d/exit ]]; do sleep 0.05; done\n" +
            "read -r code <\"$d/exit\"\n" +
            "if [[ $code == 1 ]]; then echo '[CANNOT START] a file is missing; unpack it' >&2;\n" +
            "elif [[ $code != 0 ]]; then echo '[FATAL] the main loop failed: boom' >&2; fi\n" +
            "exit \"$code\"\n");
    }

    public string Directory => _directory.Path;

    public string RunDirectory => _directory.File("run");

    public FakeEngine Engine => _engine!;

    public string Seen => File.ReadAllText(_directory.File("seen"));

    public EngineProcessOptions Options(bool paused = false, bool gpu = false) => new()
    {
        RunDirectory = RunDirectory,
        DisplayCommand = ["bash", _directory.File("display.sh")],
        EngineCommand = ["bash", _directory.File("engine.sh"), _directory.Path],
        Paused = paused,
        UseGpu = gpu,
    };

    /// <summary>Starts with a fake engine that answers on the run's socket and ends on QUIT.</summary>
    public async Task<EngineStart> StartAsync(EngineProcessOptions? options = null, Action<FakeEngine>? prepare = null)
    {
        options ??= Options();
        PrivateDirectory.Create(options.RunDirectory);
        if (!EndsAtOnce)
        {
            _engine = new FakeEngine(Path.Combine(options.RunDirectory, "s")) { Quit = () => Exit(0) };
            prepare?.Invoke(_engine);
        }
        return await EngineProcess.StartAsync(options);
    }

    /// <summary>
    /// The engine will end as soon as it is started. Such a one never opens its bridge, so no fake may listen
    /// in its place: a busy computer would let the client in before the end of the engine is on record.
    /// </summary>
    public bool EndsAtOnce => File.Exists(_directory.File("exit"));

    /// <summary>
    /// Ends the engine. The file is moved into place whole: two commands may ask at once, and a second write
    /// would empty the file while the script reads it.
    /// </summary>
    public void Exit(int code)
    {
        string partial = _directory.File($"exit.{Guid.NewGuid():N}");
        File.WriteAllText(partial, code + "\n");
        File.Move(partial, _directory.File("exit"), overwrite: true);
    }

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
        _engine?.Dispose();
        _directory.Dispose();
    }
}
