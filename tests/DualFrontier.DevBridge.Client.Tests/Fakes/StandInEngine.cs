using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace DualFrontier.DevBridge.Client.Tests.Fakes;

/// <summary>
/// The stand-in for the game in the tests of the bridge tools: a shell script for the process, a
/// <see cref="FakeEngine"/> for its end of the socket, and a script for the display. What the two have to agree
/// on stands here and nowhere else.
/// </summary>
/// <remarks>
/// The script says that it runs by writing its arguments, and only then the bridge opens, as in the game. An
/// engine that ends before that opens none: with a bridge beside a process that is about to die, a busy
/// computer lets the client in before the end of the engine is on record.
/// </remarks>
internal sealed class StandInEngine : IDisposable
{
    private readonly string _directory;
    private readonly string _noise;
    private readonly CancellationTokenSource _disposed = new();
    private CancellationTokenSource? _waiting;
    private FakeEngine? _bridge;

    /// <param name="directory">Holds the scripts, and the files by which they and the test talk.</param>
    /// <param name="noise">Printed by both scripts on their standard output; empty for none.</param>
    public StandInEngine(string directory, string noise = "")
    {
        _directory = directory;
        _noise = noise.Length == 0 ? "" : $"echo '{noise}'\n";
        File.WriteAllText(DisplayScript, _noise + "printf '7\\n' >&4\nexec sleep 600\n");
        WriteScript("");
    }

    public string DisplayScript => At("display.sh");

    public string EngineScript => At("engine.sh");

    /// <summary>The bridge of the engine that runs, or ran last.</summary>
    public FakeEngine Bridge => _bridge!;

    /// <summary>What the script was given: the environment that chooses a driver, and the arguments.</summary>
    public string Seen => File.ReadAllText(At("seen"));

    /// <summary>One argument on each line; the file is there as soon as the engine runs.</summary>
    public string ArgumentsFile => At("args");

    /// <summary>
    /// Writes the script of the engine. It runs until <see cref="Exit"/>, and its last words are those of the
    /// Launcher for that exit code. <paramref name="first"/> comes before it says that it runs.
    /// </summary>
    public void WriteScript(string first) => File.WriteAllText(
        EngineScript,
        "d=$(dirname \"$0\")\n" +
        "end() {\n" +
        "  read -r code <\"$d/exit\"\n" +
        "  if [[ $code == 1 ]]; then echo '[CANNOT START] a file is missing; unpack it' >&2;\n" +
        "  elif [[ $code != 0 ]]; then echo '[FATAL] the main loop failed: boom' >&2; fi\n" +
        "  exit \"$code\"\n" +
        "}\n" +
        _noise +
        "echo '[Mod:a] loaded'\n" +
        first +
        "if [[ -s $d/exit ]]; then end; fi\n" +
        "if [[ -e $d/ignore-term ]]; then trap '' TERM INT; fi\n" +
        "{ echo \"DISPLAY=$DISPLAY\"; echo \"LVP=${VK_LOADER_DRIVERS_SELECT-unset}\"; " +
        "echo \"SW=${MESA_VK_WSI_DEBUG-unset}\"; echo \"WAYLAND=${WAYLAND_DISPLAY-unset}\"; " +
        "echo \"CONFIG=${XDG_CONFIG_HOME-unset}\"; echo \"ARGS=$*\"; } >\"$d/seen\"\n" +
        "printf '%s\\n' \"$@\" >\"$d/args.partial\"; mv \"$d/args.partial\" \"$d/args\"\n" +
        "while [[ ! -s $d/exit ]]; do sleep 0.05; done\n" +
        "end\n");

    /// <summary>
    /// Ends the engine, or, called before the start, lets it end at once. The file is moved into place whole:
    /// two commands may ask at once, and a second write would empty it while the script reads it.
    /// </summary>
    public void Exit(int code)
    {
        string partial = At($"exit.{Guid.NewGuid():N}");
        File.WriteAllText(partial, code + "\n");
        File.Move(partial, At("exit"), overwrite: true);
    }

    /// <summary>Takes <see cref="Exit"/> back: how the last engine ended is not how the next one does.</summary>
    public void ForgetExit() => File.Delete(At("exit"));

    /// <summary>
    /// Opens the bridge of the engine that is started next, once its script runs. It is prepared before a
    /// client can reach it. The bridge of the engine before stays until then.
    /// </summary>
    public void ServeNext(Action<FakeEngine>? prepare = null)
    {
        _waiting?.Cancel();
        _waiting = CancellationTokenSource.CreateLinkedTokenSource(_disposed.Token);
        File.Delete(ArgumentsFile);
        _ = ServeAsync(prepare, _waiting.Token);
    }

    public void Dispose()
    {
        _disposed.Cancel();
        _bridge?.Dispose();
    }

    private async Task ServeAsync(Action<FakeEngine>? prepare, CancellationToken cancellation)
    {
        while (!File.Exists(ArgumentsFile))
        {
            await Task.Delay(5, cancellation).ConfigureAwait(false);
        }

        const string Socket = "--dev-bridge=";
        string[] arguments = File.ReadAllLines(ArgumentsFile);
        FakeEngine? before = _bridge;
        _ = new FakeEngine(
            arguments.First(a => a.StartsWith(Socket, StringComparison.Ordinal))[Socket.Length..],
            bridge =>
            {
                before?.Dispose();
                bridge.Quit = () => Exit(0);
                bridge.InMenu = arguments.Contains("--dev-bridge-menu");
                bridge.Paused = !bridge.InMenu && arguments.Contains("--dev-bridge-paused") ? 1 : 0;
                prepare?.Invoke(bridge);
                _bridge = bridge;
            });
    }

    private string At(string name) => Path.Combine(_directory, name);
}
