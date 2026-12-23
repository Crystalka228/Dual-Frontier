using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.DevBridge.Client;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Imaging;
using DualFrontier.DevBridge.Client.Replies;
using DualFrontier.DevBridge.Client.Runs;
using DualFrontier.DevBridge.Client.Verdicts;
using DualFrontier.Runtime.Assets;

namespace DualFrontier.DevBridge.Cli;

/// <summary>
/// The commands. Each call attaches to the engine that <c>start</c> left running, does one thing and
/// prints a verdict first; what went wrong is kept with the run for the verdict of <c>stop</c>.
/// </summary>
internal sealed partial class CliApp
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly CliContext _context;
    private readonly CliArguments _args;
    private readonly string _commandLine;

    private CliApp(CliContext context, CliArguments args, string commandLine)
    {
        _context = context;
        _args = args;
        _commandLine = commandLine;
    }

    public static async Task<int> RunAsync(IReadOnlyList<string> args, CliContext context)
    {
        Outcome outcome;
        bool json = args.Contains("--json");
        try
        {
            CliArguments parsed = CliArguments.Parse(args);
            if (parsed.Has("help") || parsed.Command is null or "help")
            {
                context.Output.Write(Help.Text);
                return parsed.Command is null && !parsed.Has("help") ? 2 : 0;
            }

            outcome = await new CliApp(context, parsed, string.Join(' ', args)).DispatchAsync().ConfigureAwait(false);
        }
        catch (UsageException ex)
        {
            outcome = Outcome.Wrong(ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PngDecoderException)
        {
            // A file the caller named, or the state directory: nothing of the engine.
            outcome = Outcome.Wrong(ex.Message);
        }

        context.Output.Write(json ? outcome.ToJson() : outcome.ToText());
        return outcome.ExitCode;
    }

    private Task<Outcome> DispatchAsync()
        => _args.Command switch
        {
            "start" => StartAsync(),
            "status" => StatusAsync(),
            "shot" => ShotAsync(),
            "pause" => TimeAsync(client => client.PauseAsync(), "paused"),
            "resume" => TimeAsync(client => client.ResumeAsync(), "released the pause"),
            "step" => StepAsync(),
            "camera" => CameraAsync(),
            "components" => ComponentsAsync(),
            "entities" => EntitiesAsync(),
            "read" => ReadAsync(),
            "log" => LogAsync(),
            "compare" => CompareAsync(),
            "stop" => StopAsync(),
            _ => throw new UsageException($"there is no command `{_args.Command}`; see --help"),
        };

    private RunStore Store() => new(Path.GetFullPath(
        _args.Value("state") ?? _context.StateDirectory, _context.CurrentDirectory));

    private DevBridgeClientOptions ClientOptions()
    {
        int? wait = _args.Int("wait", 1);
        DevBridgeClientOptions options = new();
        return wait is null
            ? options
            : options with
            {
                PendingDeadline = TimeSpan.FromSeconds(wait.Value),
                ReplyTimeout = TimeSpan.FromSeconds(wait.Value),
                ConnectTimeout = TimeSpan.FromSeconds(wait.Value),
                BusyDeadline = TimeSpan.FromSeconds(wait.Value),
            };
    }

    private static UsageException NoEngine() => new("no engine is running; `start` one");

    /// <summary>
    /// Attaches to the kept engine and runs <paramref name="action"/>; an engine that is gone is a verdict
    /// of its own.
    /// </summary>
    private async Task<Outcome> WithEngineAsync(Func<Attachment, Task<Outcome>> action)
    {
        DevBridgeClientOptions clientOptions = ClientOptions();
        RunStore store = Store();
        TrackedRun tracked = TrackedRun.Open(store.Load() ?? throw NoEngine(), store);
        if (!tracked.Run.EngineAlive)
        {
            return await GoneAsync(tracked).ConfigureAwait(false);
        }

        BridgeResult<DevBridgeClient> connected = await DevBridgeClient
            .ConnectAsync(tracked.Run.SocketPath, clientOptions, tracked.Run)
            .ConfigureAwait(false);
        if (!connected.IsOk)
        {
            return Problem(new Attachment(tracked), connected, "attaching");
        }

        await using Attachment attachment = new(tracked) { Client = connected.Value };
        return await action(attachment).ConfigureAwait(false);
    }

    private async Task<Outcome> GoneAsync(TrackedRun tracked)
    {
        RunVerdict verdict = await tracked.DiedAsync($"before `{_commandLine}`").ConfigureAwait(false);
        return new Outcome { Verdict = verdict, Text = "`stop` closes the run\n" };
    }

    private static Outcome Problem<T>(Attachment attachment, BridgeResult<T> answer, string during)
    {
        CallProblem problem = attachment.Tracked.Explain(answer, during);
        return problem.Verdict is null
            ? Outcome.Wrong(problem.Refusal!)
            : new Outcome { Verdict = problem.Verdict, Text = "`stop` closes the run\n" };
    }

    private static void TryRemove(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
